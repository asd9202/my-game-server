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
    private readonly FakePasswordHasher _hasher = new();
    private readonly LinkPasswordService _service;

    public LinkPasswordServiceTests()
    {
        _service = new LinkPasswordService(
            _accounts, _hasher, new FixedTimeProvider(_now), NullLogger<LinkPasswordService>.Instance);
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
    public async Task InsertConflictAfterPreCheck_MapsToErrorCode(LinkIdentityResult repositoryResult, ErrorCode expected)
    {
        // 사전 확인은 통과했지만 그 사이 다른 요청이 먼저 연동해 삽입이 제약에 걸린 상황.
        _accounts.LinkResultOverride = repositoryResult;

        var result = await LinkAsync("alice", Password);

        Assert.Equal(expected, result.Error);
        Assert.Null(result.Response);
    }

    [Theory]
    [InlineData(LinkIdentityResult.SubjectTaken, ErrorCode.IdentityAlreadyLinked)]
    [InlineData(LinkIdentityResult.ProviderAlreadyLinked, ErrorCode.ProviderAlreadyLinked)]
    [InlineData(LinkIdentityResult.AccountNotFound, ErrorCode.Unauthenticated)]
    public async Task PreCheckRejects_WithoutHashingOrInserting(LinkIdentityResult checkResult, ErrorCode expected)
    {
        _accounts.CheckLinkResultOverride = checkResult;

        var result = await LinkAsync("alice", Password);

        Assert.Equal(expected, result.Error);
        // 거절될 요청에는 Argon2id 비용을 쓰지 않는다.
        Assert.Equal(0, _hasher.HashCalls);
        Assert.Equal(0, _accounts.LinkCalls);
    }

    [Fact]
    public async Task UsernameOwnedByAnotherAccount_IsRejectedWithoutHashing()
    {
        _accounts.Add(IdentityProvider.Password, "alice", FakePasswordHasher.HashOf("other"));

        var result = await LinkAsync("alice", Password);

        Assert.Equal(ErrorCode.IdentityAlreadyLinked, result.Error);
        Assert.Equal(0, _hasher.HashCalls);
    }

    private Task<AuthResult<LinkPasswordResponse>> LinkAsync(string username, string password) =>
        _service.LinkAsync(AccountId, new LinkPasswordRequest { Username = username, Password = password }, Ct);
}
