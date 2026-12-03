using MyGame.LoginServer.Options;
using MyGame.LoginServer.Security;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace MyGame.LoginServer.Tests.Auth;

/// <summary>실제 Argon2id 해시를 검증한다. 해시 한 번에 수십 ms가 걸리므로 케이스를 최소로 둔다.</summary>
public sealed class Argon2PasswordHasherTests : IDisposable
{
    private readonly Argon2PasswordHasher _hasher = new(MsOptions.Create(new PasswordHashingOptions { MaxConcurrency = 2 }));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _hasher.Dispose();

    [Fact]
    public async Task Hash_ProducesArgon2idEncodingWithConfiguredParameters()
    {
        var hash = await _hasher.HashAsync("correct horse battery staple", Ct);

        Assert.StartsWith("$argon2id$v=19$m=19456,t=2,p=1$", hash);
        Assert.DoesNotContain("correct horse", hash);
        // V0001 CHECK 제약(char_length(credential_hash) <= 255)을 넘지 않아야 저장된다.
        Assert.InRange(hash.Length, 1, 255);
    }

    [Fact]
    public async Task Hash_UsesRandomSalt()
    {
        Assert.NotEqual(await _hasher.HashAsync("same-password", Ct), await _hasher.HashAsync("same-password", Ct));
    }

    [Fact]
    public async Task Verify_AcceptsCorrectAndRejectsWrongPassword()
    {
        var hash = await _hasher.HashAsync("p@ssw0rd-한글", Ct);

        Assert.True(await _hasher.VerifyAsync("p@ssw0rd-한글", hash, Ct));
        Assert.False(await _hasher.VerifyAsync("p@ssw0rd-한글 ", hash, Ct));
    }

    [Fact]
    public async Task Verify_MalformedHash_ReturnsFalse()
    {
        Assert.False(await _hasher.VerifyAsync("anything", "not-an-argon2-hash", Ct));
    }

    [Fact]
    public async Task ConcurrentCalls_BeyondLimit_AllComplete()
    {
        // 상한(2)보다 많은 호출이 동시에 와도 차례를 기다려 모두 끝나야 한다(슬롯 반환 누락이 있으면 멈춘다).
        var hashes = await Task.WhenAll(Enumerable.Range(0, 5).Select(i => _hasher.HashAsync($"password-{i}", Ct)));

        Assert.Equal(5, hashes.Distinct().Count());
    }

    [Fact]
    public async Task CancelledWhileWaiting_ThrowsWithoutHashing()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _hasher.HashAsync("password", cancelled.Token));
    }
}
