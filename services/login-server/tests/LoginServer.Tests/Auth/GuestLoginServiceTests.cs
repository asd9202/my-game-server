using Microsoft.Extensions.Logging.Abstractions;
using MyGame.LoginServer.Accounts;
using MyGame.LoginServer.Auth;
using MyGame.LoginServer.Security;
using MyGame.LoginServer.Tests.Support;
using MyGame.Protocol.Common.V1;
using MyGame.Protocol.Login.V1;

namespace MyGame.LoginServer.Tests.Auth;

/// <summary>DB·Valkey 없이 가짜 저장소로 게스트 로그인 판정 로직만 검증한다 (AGENTS.md §6.6).</summary>
public sealed class GuestLoginServiceTests
{
    private const int TtlSeconds = LoginServices.TtlSeconds;
    private const string GatewayEndpoint = LoginServices.GatewayEndpoint;
    private static readonly DateTimeOffset _now = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly FakeAccountRepository _accounts = new();
    private readonly FakeSessionStore _sessions = new();
    private readonly GuestLoginService _service;

    public GuestLoginServiceTests()
    {
        _service = new GuestLoginService(
            _accounts,
            LoginServices.CreateFinalizer(_accounts, _sessions),
            new FixedTimeProvider(_now),
            NullLogger<GuestLoginService>.Instance);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NewGuest_WithTerms_CreatesAccountAndIssuesSession()
    {
        var result = await _service.LoginAsync(new GuestLoginRequest { AgreeTerms = true }, Ct);

        var response = Assert.IsType<GuestLoginResponse>(result.Response);
        Assert.True(response.IsNewAccount);
        Assert.NotEmpty(response.GuestId);
        Assert.NotEmpty(response.GuestSecret);
        Assert.Equal(GatewayEndpoint, response.GatewayEndpoint);
        Assert.Equal((_now + TimeSpan.FromSeconds(TtlSeconds)).ToUnixTimeMilliseconds(), response.SessionExpiresAtUnixMs);

        var created = Assert.Single(_accounts.Created);
        // 비밀값 원문은 저장하지 않고 해시만 저장한다.
        Assert.NotEqual(response.GuestSecret, created.CredentialHash);
        Assert.True(GuestSecretHasher.Verify(response.GuestSecret, created.CredentialHash));
        Assert.False(created.MarketingAgreed);

        var session = Assert.Single(_sessions.Created);
        Assert.Equal(response.SessionToken, session.Token);
        Assert.Equal(created.AccountId, session.AccountId);
        Assert.Equal(TimeSpan.FromSeconds(TtlSeconds), session.Ttl);
    }

    [Fact]
    public async Task NewGuest_SessionIssueFails_DeletesCreatedAccountAndRethrows()
    {
        _sessions.FailWith = new InvalidOperationException("valkey down");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.LoginAsync(new GuestLoginRequest { AgreeTerms = true }, Ct));

        var created = Assert.Single(_accounts.Created);
        Assert.Equal(created.AccountId, Assert.Single(_accounts.Deleted));
    }

    [Fact]
    public async Task NewGuest_SessionAndDeleteBothFail_RethrowsOriginalException()
    {
        var original = new InvalidOperationException("valkey down");
        _sessions.FailWith = original;
        _accounts.DeleteFailsWith = new TimeoutException("db down");

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.LoginAsync(new GuestLoginRequest { AgreeTerms = true }, Ct));

        // 뒷정리(삭제) 실패가 원래 원인을 가리면 안 된다.
        Assert.Same(original, thrown);
    }

    [Fact]
    public async Task ExistingGuest_SessionIssueFails_DoesNotRecordLogin()
    {
        AddGuest("guest-1", "secret-1");
        _sessions.FailWith = new InvalidOperationException("valkey down");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.LoginAsync(new GuestLoginRequest { GuestId = "guest-1", GuestSecret = "secret-1" }, Ct));

        Assert.Empty(_accounts.RecordedLogins);
        Assert.Empty(_accounts.Deleted);
    }

    [Fact]
    public async Task NewGuest_WithMarketing_StoresMarketingAgreement()
    {
        await _service.LoginAsync(new GuestLoginRequest { AgreeTerms = true, AgreeMarketing = true }, Ct);

        Assert.True(Assert.Single(_accounts.Created).MarketingAgreed);
    }

    [Fact]
    public async Task NewGuest_WithoutTerms_FailsWithoutCreatingAccount()
    {
        var result = await _service.LoginAsync(new GuestLoginRequest(), Ct);

        Assert.Equal(ErrorCode.TermsNotAgreed, result.Error);
        Assert.Null(result.Response);
        Assert.Empty(_accounts.Created);
        Assert.Empty(_sessions.Created);
    }

    [Theory]
    [InlineData("only-id", "")]
    [InlineData("", "only-secret")]
    public async Task OnlyOneCredentialField_IsInvalidRequest(string guestId, string guestSecret)
    {
        var result = await _service.LoginAsync(
            new GuestLoginRequest { GuestId = guestId, GuestSecret = guestSecret, AgreeTerms = true }, Ct);

        Assert.Equal(ErrorCode.InvalidRequest, result.Error);
        Assert.Empty(_accounts.Created);
    }

    [Fact]
    public async Task TooLongInput_IsInvalidRequest()
    {
        var result = await _service.LoginAsync(
            new GuestLoginRequest { GuestId = new string('a', 1000), GuestSecret = "s" }, Ct);

        Assert.Equal(ErrorCode.InvalidRequest, result.Error);
    }

    [Fact]
    public async Task ExistingGuest_CorrectSecret_LogsInAndRecordsLogin()
    {
        var accountId = AddGuest("guest-1", "secret-1");

        var result = await _service.LoginAsync(new GuestLoginRequest { GuestId = "guest-1", GuestSecret = "secret-1" }, Ct);

        var response = Assert.IsType<GuestLoginResponse>(result.Response);
        Assert.False(response.IsNewAccount);
        Assert.Equal("guest-1", response.GuestId);
        // 비밀값은 신규 생성 때만 내려준다.
        Assert.Empty(response.GuestSecret);
        Assert.Equal(accountId, Assert.Single(_sessions.Created).AccountId);
        Assert.Equal((accountId, _now), Assert.Single(_accounts.RecordedLogins));
    }

    [Fact]
    public async Task ExistingGuest_WrongSecret_IsInvalidCredentials()
    {
        AddGuest("guest-1", "secret-1");

        var result = await _service.LoginAsync(new GuestLoginRequest { GuestId = "guest-1", GuestSecret = "wrong" }, Ct);

        Assert.Equal(ErrorCode.InvalidCredentials, result.Error);
        Assert.Empty(_sessions.Created);
        Assert.Empty(_accounts.RecordedLogins);
    }

    [Fact]
    public async Task UnknownGuest_IsInvalidCredentials()
    {
        var result = await _service.LoginAsync(new GuestLoginRequest { GuestId = "nobody", GuestSecret = "x" }, Ct);

        Assert.Equal(ErrorCode.InvalidCredentials, result.Error);
    }

    [Fact]
    public async Task DeletedAccount_IsInvalidCredentials()
    {
        AddGuest("guest-1", "secret-1", deletedAt: _now.AddDays(-1));

        var result = await _service.LoginAsync(new GuestLoginRequest { GuestId = "guest-1", GuestSecret = "secret-1" }, Ct);

        Assert.Equal(ErrorCode.InvalidCredentials, result.Error);
    }

    [Fact]
    public async Task BannedAccount_IsRejected()
    {
        AddGuest("guest-1", "secret-1", AccountStatus.Banned);

        var result = await _service.LoginAsync(new GuestLoginRequest { GuestId = "guest-1", GuestSecret = "secret-1" }, Ct);

        Assert.Equal(ErrorCode.AccountBanned, result.Error);
        Assert.Empty(_sessions.Created);
    }

    [Fact]
    public async Task SuspendedAccount_BeforeUntil_IsRejected()
    {
        AddGuest("guest-1", "secret-1", AccountStatus.Suspended, suspendedUntil: _now.AddHours(1));

        var result = await _service.LoginAsync(new GuestLoginRequest { GuestId = "guest-1", GuestSecret = "secret-1" }, Ct);

        Assert.Equal(ErrorCode.AccountSuspended, result.Error);
    }

    [Fact]
    public async Task SuspendedAccount_AfterUntil_LogsIn()
    {
        AddGuest("guest-1", "secret-1", AccountStatus.Suspended, suspendedUntil: _now.AddSeconds(-1));

        var result = await _service.LoginAsync(new GuestLoginRequest { GuestId = "guest-1", GuestSecret = "secret-1" }, Ct);

        Assert.NotNull(result.Response);
    }

    private long AddGuest(
        string guestId,
        string secret,
        AccountStatus status = AccountStatus.Active,
        DateTimeOffset? suspendedUntil = null,
        DateTimeOffset? deletedAt = null) =>
        _accounts.Add(IdentityProvider.Guest, guestId, GuestSecretHasher.Hash(secret), status, suspendedUntil, deletedAt);
}
