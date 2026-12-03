using System.Security.Cryptography;
using Isopoh.Cryptography.Argon2;
using Microsoft.Extensions.Options;
using MyGame.LoginServer.Options;

namespace MyGame.LoginServer.Security;

/// <summary>
/// Argon2id 비밀번호 해시 (AGENTS.md §5.1, ADR 0005).
/// 결과는 <c>$argon2id$v=19$m=19456,t=2,p=1$&lt;salt&gt;$&lt;hash&gt;</c> 형식의 표준(PHC) 인코딩 문자열이다.
/// salt와 파라미터가 문자열에 들어 있으므로, 나중에 파라미터를 올려도 기존 해시는 저장된 값으로 그대로 검증된다.
/// </summary>
public sealed class Argon2PasswordHasher : IPasswordHasher, IDisposable
{
    // OWASP Password Storage Cheat Sheet의 Argon2id 최소 권장값(m=19MiB, t=2, p=1).
    // 해시 한 번에 수십 ms·19MiB를 쓰므로 비밀번호 대입이 비싸진다. 대신 서버도 같은 비용을 치르므로
    // 레이트 리밋(IP별)과 아래 동시 실행 제한(서버 전체)이 CPU·메모리 고갈 공격을 막는다.
    private const int TimeCost = 2;
    private const int MemoryCostKib = 19 * 1024;
    private const int Parallelism = 1;
    private const int HashLengthBytes = 32;
    private const int SaltLengthBytes = 16;

    // IP별 레이트 리밋은 여러 IP에서 동시에 몰리는 요청을 막지 못한다. 동시에 도는 해시 수를 서버 전체에서 제한해
    // 해시가 스레드 풀과 메모리를 다 써서 헬스체크 같은 다른 요청까지 느려지는 것을 막는다.
    // 대기 시간에도 상한을 둬, 몰리는 동안 정상 사용자가 클라이언트 타임아웃까지 묶이지 않고 바로 429를 받게 한다.
    private readonly HashingSlots _slots;

    public Argon2PasswordHasher(IOptions<PasswordHashingOptions> options)
    {
        _slots = new HashingSlots(
            options.Value.MaxConcurrency, TimeSpan.FromMilliseconds(options.Value.MaxQueueWaitMilliseconds));
        DecoyHash = CreateDecoyHash();
    }

    /// <inheritdoc/>
    public string DecoyHash { get; }

    // HybridAddressing이 Argon2id다(Argon2i의 부채널 저항성 + Argon2d의 GPU 저항성). salt는 라이브러리가 난수로 만든다.
    public Task<string> HashAsync(string password, CancellationToken cancellationToken) =>
        _slots.RunAsync(
            () => Argon2.Hash(password, TimeCost, MemoryCostKib, Parallelism, Argon2Type.HybridAddressing, HashLengthBytes),
            cancellationToken);

    public Task<bool> VerifyAsync(string password, string encodedHash, CancellationToken cancellationToken) =>
        _slots.RunAsync(() => Argon2.Verify(encodedHash, password), cancellationToken);

    public void Dispose() => _slots.Dispose();

    // 실제 해시와 같은 파라미터·형식이지만 해시 부분이 난수라 어떤 비밀번호와도 맞지 않는다. 검증은 저장된 파라미터로
    // 전체 Argon2id를 계산한 뒤 비교하므로, 이 문자열의 검증 비용은 실제 해시와 같다.
    // Argon2를 계산하지 않고 인코딩만 하므로 생성자에서 즉시 만들 수 있고, 실패한 결과가 캐시되는 일도 없다.
    private static string CreateDecoyHash()
    {
        var config = new Argon2Config
        {
            Type = Argon2Type.HybridAddressing,
            Version = Argon2Version.Nineteen,
            TimeCost = TimeCost,
            MemoryCost = MemoryCostKib,
            Lanes = Parallelism,
            Threads = Parallelism,
            HashLength = HashLengthBytes,
            Salt = RandomNumberGenerator.GetBytes(SaltLengthBytes),
        };
        return config.EncodeString(RandomNumberGenerator.GetBytes(HashLengthBytes));
    }
}
