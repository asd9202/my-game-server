using Isopoh.Cryptography.Argon2;

namespace MyGame.LoginServer.Security;

/// <summary>
/// Argon2id 비밀번호 해시 (AGENTS.md §5.1, ADR 0005).
/// 결과는 <c>$argon2id$v=19$m=19456,t=2,p=1$&lt;salt&gt;$&lt;hash&gt;</c> 형식의 표준(PHC) 인코딩 문자열이다.
/// salt와 파라미터가 문자열에 들어 있으므로, 나중에 파라미터를 올려도 기존 해시는 저장된 값으로 그대로 검증된다.
/// </summary>
public sealed class Argon2PasswordHasher : IPasswordHasher
{
    // OWASP Password Storage Cheat Sheet의 Argon2id 최소 권장값(m=19MiB, t=2, p=1).
    // 해시 한 번에 수십 ms·19MiB를 쓰므로 비밀번호 대입이 비싸진다. 대신 서버도 같은 비용을 치르므로
    // 로그인 엔드포인트의 레이트 리밋이 CPU·메모리 고갈 공격을 막는 역할을 한다.
    private const int TimeCost = 2;
    private const int MemoryCostKib = 19 * 1024;
    private const int Parallelism = 1;
    private const int HashLengthBytes = 32;

    // HybridAddressing이 Argon2id다(Argon2i의 부채널 저항성 + Argon2d의 GPU 저항성). salt는 라이브러리가 난수로 만든다.
    public string Hash(string password) =>
        Argon2.Hash(password, TimeCost, MemoryCostKib, Parallelism, Argon2Type.HybridAddressing, HashLengthBytes);

    public bool Verify(string password, string encodedHash) => Argon2.Verify(encodedHash, password);
}
