using MyGame.LoginServer.Security;

namespace MyGame.LoginServer.Tests.Support;

/// <summary>Argon2id 비용 없이 해시를 흉내 내고, Verify 호출 횟수를 센다. 실제 해시는 Argon2PasswordHasherTests에서 검증한다.</summary>
internal sealed class FakePasswordHasher : IPasswordHasher
{
    private const string Prefix = "fake:";

    public int VerifyCalls { get; private set; }

    public static string HashOf(string password) => Prefix + password;

    public string Hash(string password) => HashOf(password);

    public bool Verify(string password, string encodedHash)
    {
        VerifyCalls++;
        return encodedHash == HashOf(password);
    }
}
