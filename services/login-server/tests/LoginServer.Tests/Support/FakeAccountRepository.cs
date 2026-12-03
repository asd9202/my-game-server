using MyGame.LoginServer.Accounts;
using MyGame.LoginServer.Auth;
using MyGame.Protocol.Common.V1;

namespace MyGame.LoginServer.Tests.Support;

/// <summary>메모리 안에서 동작하는 계정 저장소. 로그인 서비스 단위 테스트에서 DB 대신 쓴다.</summary>
internal sealed class FakeAccountRepository : IAccountRepository
{
    private readonly Dictionary<(IdentityProvider, string), AccountIdentity> _identities = [];
    private long _nextAccountId = 1;

    public List<(long AccountId, IdentityProvider Provider, string Subject, string CredentialHash, bool MarketingAgreed)> Created { get; } = [];

    public List<(long AccountId, DateTimeOffset At)> RecordedLogins { get; } = [];

    public List<(string Subject, DateTimeOffset LockedUntil)> RecordedFailures { get; } = [];

    public List<(long AccountId, string Subject, string CredentialHash)> Linked { get; } = [];

    public List<long> Deleted { get; } = [];

    public Exception? DeleteFailsWith { get; set; }

    /// <summary>다음 Create 호출 직전에 실행된다. 동시 요청이 먼저 계정을 만든 상황을 흉내 낼 때 쓴다.</summary>
    public Action? BeforeCreate { get; set; }

    /// <summary>Create가 중복으로 실패하기 직전에 실행된다. 먼저 만든 계정이 보상 삭제로 사라진 상황을 흉내 낼 때 쓴다.</summary>
    public Action? OnDuplicate { get; set; }

    public LinkIdentityResult? LinkResultOverride { get; set; }

    public int LinkCalls { get; private set; }

    public void Remove(IdentityProvider provider, string subject) => _identities.Remove((provider, subject));

    public long Add(
        IdentityProvider provider,
        string subject,
        string credentialHash,
        AccountStatus status = AccountStatus.Active,
        DateTimeOffset? suspendedUntil = null,
        DateTimeOffset? deletedAt = null,
        int failedLoginCount = 0,
        DateTimeOffset? lockedUntil = null)
    {
        var accountId = _nextAccountId++;
        _identities[(provider, subject)] = new AccountIdentity(
            accountId, credentialHash, failedLoginCount, lockedUntil, status, suspendedUntil, deletedAt);
        return accountId;
    }

    public AccountIdentity? Get(IdentityProvider provider, string subject) => _identities.GetValueOrDefault((provider, subject));

    public Task<long> CreateAccountWithIdentityAsync(
        IdentityProvider provider, string subject, string credentialHash, DateTimeOffset now, bool marketingAgreed, CancellationToken cancellationToken)
    {
        var before = BeforeCreate;
        BeforeCreate = null;
        before?.Invoke();

        if (_identities.ContainsKey((provider, subject)))
        {
            OnDuplicate?.Invoke();
            return Task.FromException<long>(new DuplicateIdentityException(new InvalidOperationException("duplicate")));
        }

        var accountId = Add(provider, subject, credentialHash);
        Created.Add((accountId, provider, subject, credentialHash, marketingAgreed));
        return Task.FromResult(accountId);
    }

    public Task DeleteUnusedAccountAsync(long accountId, CancellationToken cancellationToken)
    {
        if (DeleteFailsWith is not null)
        {
            return Task.FromException(DeleteFailsWith);
        }

        Deleted.Add(accountId);
        return Task.CompletedTask;
    }

    public Task<AccountIdentity?> FindIdentityAsync(IdentityProvider provider, string subject, CancellationToken cancellationToken) =>
        Task.FromResult(Get(provider, subject));

    public Task RecordLoginAsync(
        long accountId, IdentityProvider provider, string subject, DateTimeOffset now, CancellationToken cancellationToken)
    {
        RecordedLogins.Add((accountId, now));
        if (Get(provider, subject) is { } identity)
        {
            _identities[(provider, subject)] = identity with { FailedLoginCount = 0, LockedUntil = null };
        }

        return Task.CompletedTask;
    }

    public Task<bool> RecordFailedLoginAsync(
        IdentityProvider provider, string subject, int maxFailedAttempts, DateTimeOffset now, DateTimeOffset lockedUntil, CancellationToken cancellationToken)
    {
        RecordedFailures.Add((subject, lockedUntil));
        var identity = Get(provider, subject)!;
        if (identity.LockedUntil > now)
        {
            return Task.FromResult(false);
        }

        var count = identity.FailedLoginCount + 1;
        var locked = count >= maxFailedAttempts;
        _identities[(provider, subject)] = locked
            ? identity with { FailedLoginCount = 0, LockedUntil = lockedUntil }
            : identity with { FailedLoginCount = count };
        return Task.FromResult(locked);
    }

    /// <summary>사전 확인 결과를 바꾼다. null이면 저장된 로그인 수단으로 판정한다.</summary>
    public LinkIdentityResult? CheckLinkResultOverride { get; set; }

    public Task<LinkIdentityResult> CheckLinkAsync(
        long accountId, IdentityProvider provider, string subject, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (CheckLinkResultOverride is { } overridden)
        {
            return Task.FromResult(overridden);
        }

        // 계정 상태는 로그인 수단 행마다 들고 있으므로, 이 계정의 행이 있으면 그 상태로 본다(PostgresAccountRepository와 같은 규칙).
        var own = _identities.Where(kv => kv.Value.AccountId == accountId).ToList();
        if (own.Count > 0 && (own[0].Value.DeletedAt is not null || IsLoginBlocked(own[0].Value, now)))
        {
            return Task.FromResult(LinkIdentityResult.AccountNotFound);
        }

        if (Get(provider, subject) is { } owner)
        {
            return Task.FromResult(owner.AccountId == accountId ? LinkIdentityResult.ProviderAlreadyLinked : LinkIdentityResult.SubjectTaken);
        }

        return Task.FromResult(own.Any(kv => kv.Key.Item1 == provider)
            ? LinkIdentityResult.ProviderAlreadyLinked
            : LinkIdentityResult.Linked);
    }

    private static bool IsLoginBlocked(AccountIdentity identity, DateTimeOffset now) =>
        LoginFinalizer.CheckStatus(identity, now) != ErrorCode.Unspecified;

    public Task<LinkIdentityResult> LinkIdentityAsync(
        long accountId, IdentityProvider provider, string subject, string credentialHash, DateTimeOffset now, CancellationToken cancellationToken)
    {
        LinkCalls++;
        if (LinkResultOverride is { } overridden)
        {
            return Task.FromResult(overridden);
        }

        if (_identities.ContainsKey((provider, subject)))
        {
            return Task.FromResult(LinkIdentityResult.SubjectTaken);
        }

        Linked.Add((accountId, subject, credentialHash));
        _identities[(provider, subject)] = new AccountIdentity(accountId, credentialHash, 0, null, AccountStatus.Active, null, null);
        return Task.FromResult(LinkIdentityResult.Linked);
    }
}
