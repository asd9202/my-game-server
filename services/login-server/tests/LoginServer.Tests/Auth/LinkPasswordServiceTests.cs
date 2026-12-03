using Microsoft.Extensions.Logging.Abstractions;
using MyGame.LoginServer.Accounts;
using MyGame.LoginServer.Auth;
using MyGame.LoginServer.Tests.Support;
using MyGame.Protocol.Common.V1;
using MyGame.Protocol.Login.V1;

namespace MyGame.LoginServer.Tests.Auth;

public sealed class LinkPasswordServiceTests
{
    private const long AccountId = 42;
    private const string Password = "correct-password";
    private static readonly DateTimeOffset _now = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly FakeAccountRepository _accounts = new();
    private readonly LinkPasswordService _service;

    public LinkPasswordServiceTests()
    {
        _service = new LinkPasswordService(
            _accounts, new FakePasswordHasher(), new FixedTimeProvider(_now), NullLogger<LinkPasswordService>.Instance);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ValidRequest_LinksNormalizedUsernameWithHash()
    {
        var result = await LinkAsync("Alice", Password);

        Assert.NotNull(result.Response);
        var linked = Assert.Single(_accounts.Linked);
        Assert.Equal((AccountId, "alice", FakePasswordHasher.HashOf(Password)), linked);
    }

    [Theory]
    [InlineData("abc", Password, ErrorCode.InvalidUsername)]
    [InlineData("bad-name", Password, ErrorCode.InvalidUsername)]
    [InlineData("alice", "short", ErrorCode.InvalidPassword)]
    public async Task PolicyViolation_IsRejectedWithoutLinking(string username, string password, ErrorCode expected)
    {
        var result = await LinkAsync(username, password);

        Assert.Equal(expected, result.Error);
        Assert.Empty(_accounts.Linked);
    }

    [Theory]
    [InlineData(LinkIdentityResult.SubjectTaken, ErrorCode.IdentityAlreadyLinked)]
    [InlineData(LinkIdentityResult.ProviderAlreadyLinked, ErrorCode.ProviderAlreadyLinked)]
    [InlineData(LinkIdentityResult.AccountNotFound, ErrorCode.Unauthenticated)]
    public async Task RepositoryConflict_MapsToErrorCode(LinkIdentityResult repositoryResult, ErrorCode expected)
    {
        _accounts.LinkResultOverride = repositoryResult;

        var result = await LinkAsync("alice", Password);

        Assert.Equal(expected, result.Error);
        Assert.Null(result.Response);
    }

    private Task<AuthResult<LinkPasswordResponse>> LinkAsync(string username, string password) =>
        _service.LinkAsync(AccountId, new LinkPasswordRequest { Username = username, Password = password }, Ct);
}
