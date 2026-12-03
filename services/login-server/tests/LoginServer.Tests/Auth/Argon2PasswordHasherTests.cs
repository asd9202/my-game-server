using MyGame.LoginServer.Security;

namespace MyGame.LoginServer.Tests.Auth;

/// <summary>실제 Argon2id 해시를 검증한다. 해시 한 번에 수십 ms가 걸리므로 케이스를 최소로 둔다.</summary>
public sealed class Argon2PasswordHasherTests
{
    private readonly Argon2PasswordHasher _hasher = new();

    [Fact]
    public void Hash_ProducesArgon2idEncodingWithConfiguredParameters()
    {
        var hash = _hasher.Hash("correct horse battery staple");

        Assert.StartsWith("$argon2id$v=19$m=19456,t=2,p=1$", hash);
        Assert.DoesNotContain("correct horse", hash);
        // V0001 CHECK 제약(char_length(credential_hash) <= 255)을 넘지 않아야 저장된다.
        Assert.InRange(hash.Length, 1, 255);
    }

    [Fact]
    public void Hash_UsesRandomSalt()
    {
        Assert.NotEqual(_hasher.Hash("same-password"), _hasher.Hash("same-password"));
    }

    [Fact]
    public void Verify_AcceptsCorrectAndRejectsWrongPassword()
    {
        var hash = _hasher.Hash("p@ssw0rd-한글");

        Assert.True(_hasher.Verify("p@ssw0rd-한글", hash));
        Assert.False(_hasher.Verify("p@ssw0rd-한글 ", hash));
    }

    [Fact]
    public void Verify_MalformedHash_ReturnsFalse()
    {
        Assert.False(_hasher.Verify("anything", "not-an-argon2-hash"));
    }
}
