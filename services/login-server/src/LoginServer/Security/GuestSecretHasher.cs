using System.Security.Cryptography;
using System.Text;

namespace MyGame.LoginServer.Security;

/// <summary>
/// 게스트 비밀값 해시 (ADR 0003).
/// 게스트 비밀값은 서버가 만든 256비트 난수라 사람이 정한 비밀번호와 달리 무차별 대입이 불가능하다.
/// 그래서 일부러 느리게 만든 Argon2id 대신 SHA-256을 쓴다(API 키를 저장하는 방식과 같다).
/// 로그인마다 수십 ms·수십 MB를 쓰지 않으므로 대량 요청으로 CPU를 고갈시키는 공격 여지도 줄어든다.
/// </summary>
public static class GuestSecretHasher
{
    // 나중에 알고리즘을 바꿔도 저장된 값이 어떤 방식인지 구분할 수 있도록 접두사를 붙인다.
    private const string Prefix = "sha256:";

    public static string Hash(string secret) =>
        Prefix + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    public static bool Verify(string secret, string storedHash) =>
        // 비교 시간이 일치하는 앞부분 길이에 따라 달라지지 않도록 고정 시간 비교를 쓴다.
        CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(Hash(secret)),
            Encoding.UTF8.GetBytes(storedHash));
}
