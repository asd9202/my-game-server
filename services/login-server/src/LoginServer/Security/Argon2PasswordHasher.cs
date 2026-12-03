using Isopoh.Cryptography.Argon2;
using Microsoft.Extensions.Options;
using MyGame.LoginServer.Options;

namespace MyGame.LoginServer.Security;

/// <summary>
/// Argon2id 비밀번호 해시 (AGENTS.md §5.1, ADR 0005).
/// 결과는 <c>$argon2id$v=19$m=19456,t=2,p=1$&lt;salt&gt;$&lt;hash&gt;</c> 형식의 표준(PHC) 인코딩 문자열이다.
/// salt와 파라미터가 문자열에 들어 있으므로, 나중에 파라미터를 올려도 기존 해시는 저장된 값으로 그대로 검증된다.
/// </summary>
public sealed class Argon2PasswordHasher(IOptions<PasswordHashingOptions> options) : IPasswordHasher, IDisposable
{
    // OWASP Password Storage Cheat Sheet의 Argon2id 최소 권장값(m=19MiB, t=2, p=1).
    // 해시 한 번에 수십 ms·19MiB를 쓰므로 비밀번호 대입이 비싸진다. 대신 서버도 같은 비용을 치르므로
    // 레이트 리밋(IP별)과 아래 동시 실행 제한(서버 전체)이 CPU·메모리 고갈 공격을 막는다.
    private const int TimeCost = 2;
    private const int MemoryCostKib = 19 * 1024;
    private const int Parallelism = 1;
    private const int HashLengthBytes = 32;

    // IP별 레이트 리밋은 여러 IP에서 동시에 몰리는 요청을 막지 못한다. 동시에 도는 해시 수를 서버 전체에서 제한해
    // 해시가 스레드 풀과 메모리를 다 써서 헬스체크 같은 다른 요청까지 느려지는 것을 막는다.
    // 기다리는 요청은 WaitAsync로 스레드를 놓아 두므로, 대기열이 길어져도 스레드 풀은 고갈되지 않는다.
    private readonly SemaphoreSlim _slots = new(options.Value.MaxConcurrency, options.Value.MaxConcurrency);

    // HybridAddressing이 Argon2id다(Argon2i의 부채널 저항성 + Argon2d의 GPU 저항성). salt는 라이브러리가 난수로 만든다.
    public Task<string> HashAsync(string password, CancellationToken cancellationToken) =>
        RunLimitedAsync(
            () => Argon2.Hash(password, TimeCost, MemoryCostKib, Parallelism, Argon2Type.HybridAddressing, HashLengthBytes),
            cancellationToken);

    public Task<bool> VerifyAsync(string password, string encodedHash, CancellationToken cancellationToken) =>
        RunLimitedAsync(() => Argon2.Verify(encodedHash, password), cancellationToken);

    public void Dispose() => _slots.Dispose();

    private async Task<T> RunLimitedAsync<T>(Func<T> compute, CancellationToken cancellationToken)
    {
        await _slots.WaitAsync(cancellationToken);
        try
        {
            // 차례를 얻은 뒤의 계산은 동기로 한다. Task.Run으로 넘겨도 같은 스레드 풀에서 돌 뿐 이득이 없다.
            return compute();
        }
        finally
        {
            _slots.Release();
        }
    }
}
