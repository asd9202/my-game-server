using MyGame.LoginServer.Security;

namespace MyGame.LoginServer.Tests.Support;

/// <summary>Argon2id 비용 없이 해시를 흉내 내고, 호출 횟수를 센다. 실제 해시는 Argon2PasswordHasherTests에서 검증한다.</summary>
internal sealed class FakePasswordHasher : IPasswordHasher
{
    private const string Prefix = "fake:";

    public int HashCalls { get; private set; }

    public int VerifyCalls { get; private set; }

    /// <summary>true면 해시 대기열이 꽉 찬 것처럼 모든 호출이 <see cref="PasswordHasherBusyException"/>을 던진다.</summary>
    public bool Busy { get; set; }

    // HashOf가 붙이는 접두사가 없으므로 어떤 비밀번호와도 맞지 않는다.
    public string DecoyHash => "decoy";

    public static string HashOf(string password) => Prefix + password;

    public Task<string> HashAsync(string password, CancellationToken cancellationToken)
    {
        ThrowIfBusy();
        HashCalls++;
        return Task.FromResult(HashOf(password));
    }

    public Task<bool> VerifyAsync(string password, string encodedHash, CancellationToken cancellationToken)
    {
        ThrowIfBusy();
        VerifyCalls++;
        return Task.FromResult(encodedHash == HashOf(password));
    }

    private void ThrowIfBusy()
    {
        if (Busy)
        {
            throw new PasswordHasherBusyException();
        }
    }
}
