using MyGame.LoginServer.Security;

namespace MyGame.LoginServer.Tests.Auth;

public sealed class GuestSecretHasherTests
{
    [Fact]
    public void Verify_SameSecret_ReturnsTrue()
    {
        var hash = GuestSecretHasher.Hash("secret-a");

        Assert.True(GuestSecretHasher.Verify("secret-a", hash));
    }

    [Fact]
    public void Verify_DifferentSecret_ReturnsFalse()
    {
        var hash = GuestSecretHasher.Hash("secret-a");

        Assert.False(GuestSecretHasher.Verify("secret-b", hash));
    }

    [Fact]
    public void Hash_DoesNotContainSecret_AndHasAlgorithmPrefix()
    {
        var hash = GuestSecretHasher.Hash("secret-a");

        Assert.StartsWith("sha256:", hash);
        Assert.DoesNotContain("secret-a", hash);
    }

    [Fact]
    public void RandomTokens_AreUrlSafeAndUnique()
    {
        var a = RandomTokens.Create(32);
        var b = RandomTokens.Create(32);

        // 32바이트 → base64url 패딩 없이 43자.
        Assert.Equal(43, a.Length);
        Assert.NotEqual(a, b);
        Assert.Matches("^[A-Za-z0-9_-]+$", a);
    }
}
