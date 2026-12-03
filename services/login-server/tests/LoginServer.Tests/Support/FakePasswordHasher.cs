using MyGame.LoginServer.Security;

namespace MyGame.LoginServer.Tests.Support;

/// <summary>Argon2id 비용 없이 해시를 흉내 내고, 호출 횟수를 센다. 실제 해시는 Argon2PasswordHasherTests에서 검증한다.</summary>
internal sealed class FakePasswordHasher : IPasswordHasher
{
    private const string Prefix = "fake:";

    public int HashCalls { get; private set; }

    public int VerifyCalls { get; private set; }

    public static string HashOf(string password) => Prefix + password;

    public Task<string> HashAsync(string password, CancellationToken cancellationToken)
    {
        HashCalls++;
        return Task.FromResult(HashOf(password));
    }

    public Task<bool> VerifyAsync(string password, string encodedHash, CancellationToken cancellationToken)
    {
        VerifyCalls++;
        return Task.FromResult(encodedHash == HashOf(password));
    }
}
