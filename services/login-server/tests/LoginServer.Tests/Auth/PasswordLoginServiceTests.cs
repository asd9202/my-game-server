using Microsoft.Extensions.Logging.Abstractions;
using MyGame.LoginServer.Accounts;
using MyGame.LoginServer.Auth;
using MyGame.LoginServer.Options;
using MyGame.LoginServer.Tests.Support;
using MyGame.Protocol.Common.V1;
using MyGame.Protocol.Login.V1;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace MyGame.LoginServer.Tests.Auth;

/// <summary>DB·Valkey·Argon2id 없이 가짜 구현으로 아이디/비밀번호 로그인 판정 로직만 검증한다 (AGENTS.md §6.6).</summary>
public sealed class PasswordLoginServiceTests
{
    private const string Username = "alice";
    private const string Password = "correct-password";
    private const int MaxFailedAttempts = 3;
    private const int LockoutSeconds = 900;
    private static readonly DateTimeOffset _now = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly FakeAccountRepository _accounts = new();
    private readonly FakeSessionStore _sessions = new();
    private readonly FakePasswordHasher _hasher = new();
    private readonly PasswordLoginService _service;

    public PasswordLoginServiceTests()
    {
        _service = new PasswordLoginService(
            _accounts,
            _hasher,
            LoginServices.CreateFinalizer(_accounts, _sessions),
            new FixedTimeProvider(_now),
            MsOptions.Create(new PasswordLoginOptions { MaxFailedAttempts = MaxFailedAttempts, LockoutSeconds = LockoutSeconds }),
            NullLogger<PasswordLoginService>.Instance);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NewUsername_WithTerms_CreatesAccountAndIssuesSession()
    {
        var result = await LoginAsync(Username, Password, agreeTerms: true, agreeMarketing: true);

        var response = Assert.IsType<PasswordLoginResponse>(result.Response);
        Assert.True(response.IsNewAccount);
        Assert.Equal(LoginServices.GatewayEndpoint, response.GatewayEndpoint);

        var created = Assert.Single(_accounts.Created);
        Assert.Equal(IdentityProvider.Password, created.Provider);
        Assert.Equal(Username, created.Subject);
        // 비밀번호 원문이 아니라 해시를 저장한다.
        Assert.Equal(FakePasswordHasher.HashOf(Password), created.CredentialHash);
        Assert.True(created.MarketingAgreed);
        Assert.Equal(created.AccountId, Assert.Single(_sessions.Created).AccountId);
    }

    [Fact]
    public async Task NewUsername_IsNormalizedToLowercase()
    {
        await LoginAsync("Alice", Password, agreeTerms: true);

        Assert.Equal(Username, Assert.Single(_accounts.Created).Subject);
    }

    [Fact]
    public async Task NewUsername_WithoutTerms_FailsWithoutCreatingAccount()
    {
        var result = await LoginAsync(Username, Password);

        Assert.Equal(ErrorCode.TermsNotAgreed, result.Error);
        Assert.Empty(_accounts.Created);
        Assert.Empty(_sessions.Created);
    }

    [Theory]
    [InlineData("abc", Password, ErrorCode.InvalidUsername)] // 새 아이디 최소 길이 미달
    [InlineData(Username, "short", ErrorCode.InvalidPassword)] // 새 비밀번호 최소 길이 미달
    public async Task NewUsername_PolicyViolation_IsCheckedBeforeTerms(string username, string password, ErrorCode expected)
    {
        // 약관에 동의하지 않았어도 정책 위반을 먼저 알려 준다.
        var result = await LoginAsync(username, password);

        Assert.Equal(expected, result.Error);
        Assert.Empty(_accounts.Created);
    }

    [Theory]
    [InlineData("bad-name!")]
    [InlineData("")]
    public async Task MalformedUsername_IsInvalidUsername(string username)
    {
        var result = await LoginAsync(username, Password, agreeTerms: true);

        Assert.Equal(ErrorCode.InvalidUsername, result.Error);
    }

    [Fact]
    public async Task TooLongPassword_IsInvalidPasswordWithoutHashing()
    {
        AddUser();

        var result = await LoginAsync(Username, new string('p', 129));

        Assert.Equal(ErrorCode.InvalidPassword, result.Error);
        Assert.Equal(0, _hasher.VerifyCalls);
    }

    [Fact]
    public async Task ExistingUser_CorrectPassword_LogsInAndRecordsLogin()
    {
        var accountId = AddUser(failedLoginCount: 2);

        var result = await LoginAsync(Username, Password);

        var response = Assert.IsType<PasswordLoginResponse>(result.Response);
        Assert.False(response.IsNewAccount);
        Assert.Empty(_accounts.Created);
        Assert.Equal(accountId, Assert.Single(_sessions.Created).AccountId);
        Assert.Equal((accountId, _now), Assert.Single(_accounts.RecordedLogins));
        // 성공하면 연속 실패 횟수가 초기화된다.
        Assert.Equal(0, _accounts.Get(IdentityProvider.Password, Username)!.FailedLoginCount);
    }

    [Fact]
    public async Task ExistingUser_ShortPasswordUnderCurrentPolicy_StillLogsIn()
    {
        // 정책이 강화되기 전에 만든 짧은 아이디·비밀번호도 계속 로그인할 수 있어야 한다.
        _accounts.Add(IdentityProvider.Password, "bob", FakePasswordHasher.HashOf("short"));

        var result = await LoginAsync("bob", "short");

        Assert.NotNull(result.Response);
    }

    [Fact]
    public async Task ExistingUser_WrongPassword_RecordsFailureWithoutSession()
    {
        AddUser();

        var result = await LoginAsync(Username, "wrong-password");

        Assert.Equal(ErrorCode.InvalidCredentials, result.Error);
        Assert.Empty(_sessions.Created);
        Assert.Empty(_accounts.RecordedLogins);
        var failure = Assert.Single(_accounts.RecordedFailures);
        Assert.Equal(_now + TimeSpan.FromSeconds(LockoutSeconds), failure.LockedUntil);
    }

    [Fact]
    public async Task ExistingUser_WrongPassword_DoesNotCreateAccountEvenWithTerms()
    {
        AddUser();

        await LoginAsync(Username, "wrong-password", agreeTerms: true);

        Assert.Empty(_accounts.Created);
    }

    [Fact]
    public async Task RepeatedFailures_LockIdentity_ThenCorrectPasswordIsRejectedWithoutVerify()
    {
        AddUser();
        for (var i = 0; i < MaxFailedAttempts; i++)
        {
            Assert.Equal(ErrorCode.InvalidCredentials, (await LoginAsync(Username, "wrong-password")).Error);
        }

        var verifyCallsBefore = _hasher.VerifyCalls;
        var result = await LoginAsync(Username, Password);

        Assert.Equal(ErrorCode.IdentityLocked, result.Error);
        // 잠긴 동안에는 비밀번호를 검증하지 않는다(정답 여부가 드러나지 않고 해시 비용도 쓰지 않는다).
        Assert.Equal(verifyCallsBefore, _hasher.VerifyCalls);
        Assert.Empty(_sessions.Created);
    }

    [Fact]
    public async Task ExpiredLock_WrongPassword_CountsAgain()
    {
        AddUser(lockedUntil: _now.AddSeconds(-1));

        var result = await LoginAsync(Username, "wrong-password");

        Assert.Equal(ErrorCode.InvalidCredentials, result.Error);
        Assert.Equal(1, _accounts.Get(IdentityProvider.Password, Username)!.FailedLoginCount);
    }

    [Fact]
    public async Task ExpiredLock_AllowsLogin()
    {
        AddUser(lockedUntil: _now.AddSeconds(-1));

        var result = await LoginAsync(Username, Password);

        Assert.NotNull(result.Response);
    }

    [Fact]
    public async Task DeletedAccount_IsInvalidCredentials_AfterDecoyVerify()
    {
        AddUser(deletedAt: _now.AddDays(-1));

        var result = await LoginAsync(Username, Password, agreeTerms: true);

        Assert.Equal(ErrorCode.InvalidCredentials, result.Error);
        // 맞는 비밀번호여도 거절하지만, 활성 계정과 응답 시간이 같도록 허수 해시로 검증을 한 번 한다.
        Assert.Equal(1, _hasher.VerifyCalls);
        // 탈퇴 계정은 잠금 대상이 아니므로 실패를 기록하지 않는다.
        Assert.Empty(_accounts.RecordedFailures);
        // 탈퇴한 아이디로 새 계정을 만들지 않는다.
        Assert.Empty(_accounts.Created);
    }

    [Fact]
    public async Task BannedAccount_CorrectPassword_IsRejected()
    {
        AddUser(status: AccountStatus.Banned);

        var result = await LoginAsync(Username, Password);

        Assert.Equal(ErrorCode.AccountBanned, result.Error);
        Assert.Empty(_sessions.Created);
    }

    [Fact]
    public async Task BannedAccount_WrongPassword_DoesNotRevealStatus()
    {
        AddUser(status: AccountStatus.Banned);

        var result = await LoginAsync(Username, "wrong-password");

        Assert.Equal(ErrorCode.InvalidCredentials, result.Error);
    }

    [Fact]
    public async Task ConcurrentCreate_SamePassword_LogsIntoExistingAccount()
    {
        // 조회 직후 다른 요청이 같은 아이디·비밀번호로 먼저 계정을 만든 상황.
        long existingId = 0;
        _accounts.BeforeCreate = () => existingId = AddUser();

        var result = await LoginAsync(Username, Password, agreeTerms: true);

        var response = Assert.IsType<PasswordLoginResponse>(result.Response);
        Assert.False(response.IsNewAccount);
        Assert.Equal(existingId, Assert.Single(_sessions.Created).AccountId);
    }

    [Fact]
    public async Task ConcurrentCreate_DifferentPassword_IsInvalidCredentials()
    {
        _accounts.BeforeCreate = () => _accounts.Add(IdentityProvider.Password, Username, FakePasswordHasher.HashOf("someone-else"));

        var result = await LoginAsync(Username, Password, agreeTerms: true);

        Assert.Equal(ErrorCode.InvalidCredentials, result.Error);
        Assert.Empty(_sessions.Created);
    }

    [Fact]
    public async Task ConcurrentCreate_FirstAccountRolledBack_RetriesAndCreates()
    {
        // 조회 직후 다른 요청이 먼저 계정을 만들었다가, 세션 발급 실패로 보상 삭제까지 끝낸 상황.
        _accounts.BeforeCreate = () => AddUser();
        _accounts.OnDuplicate = () => _accounts.Remove(IdentityProvider.Password, Username);

        var result = await LoginAsync(Username, Password, agreeTerms: true);

        var response = Assert.IsType<PasswordLoginResponse>(result.Response);
        Assert.True(response.IsNewAccount);
        var created = Assert.Single(_accounts.Created);
        Assert.Equal(created.AccountId, Assert.Single(_sessions.Created).AccountId);
        // 해시는 재시도해도 한 번만 계산한다.
        Assert.Equal(1, _hasher.HashCalls);
    }

    [Fact]
    public async Task ConcurrentCreate_RolledBackEveryTime_GivesUpAfterRetry()
    {
        // 생성할 때마다 같은 일이 반복되면(세션 저장소 장애가 계속되는 경우) 무한히 재시도하지 않는다.
        _accounts.OnDuplicate = () => _accounts.Remove(IdentityProvider.Password, Username);
        _accounts.BeforeCreate = AddUserBeforeEveryCreate;

        await Assert.ThrowsAsync<DuplicateIdentityException>(() => LoginAsync(Username, Password, agreeTerms: true));
        Assert.Empty(_accounts.Created);

        void AddUserBeforeEveryCreate()
        {
            AddUser();
            _accounts.BeforeCreate = AddUserBeforeEveryCreate;
        }
    }

    [Fact]
    public async Task NewUsername_SessionIssueFails_DeletesCreatedAccountAndRethrows()
    {
        _sessions.FailWith = new InvalidOperationException("valkey down");

        await Assert.ThrowsAsync<InvalidOperationException>(() => LoginAsync(Username, Password, agreeTerms: true));

        Assert.Equal(Assert.Single(_accounts.Created).AccountId, Assert.Single(_accounts.Deleted));
    }

    [Fact]
    public async Task ExistingUser_SessionIssueFails_DoesNotRecordLogin()
    {
        AddUser();
        _sessions.FailWith = new InvalidOperationException("valkey down");

        await Assert.ThrowsAsync<InvalidOperationException>(() => LoginAsync(Username, Password));

        Assert.Empty(_accounts.RecordedLogins);
        Assert.Empty(_accounts.Deleted);
    }

    private Task<AuthResult<PasswordLoginResponse>> LoginAsync(
        string username, string password, bool agreeTerms = false, bool agreeMarketing = false) =>
        _service.LoginAsync(
            new PasswordLoginRequest { Username = username, Password = password, AgreeTerms = agreeTerms, AgreeMarketing = agreeMarketing },
            Ct);

    private long AddUser(
        AccountStatus status = AccountStatus.Active,
        DateTimeOffset? deletedAt = null,
        int failedLoginCount = 0,
        DateTimeOffset? lockedUntil = null) =>
        _accounts.Add(
            IdentityProvider.Password,
            Username,
            FakePasswordHasher.HashOf(Password),
            status,
            deletedAt: deletedAt,
            failedLoginCount: failedLoginCount,
            lockedUntil: lockedUntil);
}
