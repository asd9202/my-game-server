using Dapper;
using Npgsql;

namespace MyGame.LoginServer.Accounts;

/// <summary>Npgsql + Dapper 기반 계정 저장소 (ADR 0004). SQL은 모두 파라미터 바인딩으로 실행한다 (AGENTS.md §5.1).</summary>
public sealed class PostgresAccountRepository(NpgsqlDataSource dataSource) : IAccountRepository
{
    // 계정 행과 로그인 수단 행을 문장 하나로 만든다. 데이터 변경 CTE도 한 문장이라 원자적으로 실행되므로
    // 명시적 트랜잭션 없이도 "계정만 생기고 로그인 수단은 없는" 상태가 남지 않는다.
    private const string CreateGuestSql = """
        WITH new_account AS (
            INSERT INTO accounts (terms_agreed_at, marketing_agreed_at, last_login_at)
            VALUES (@Now, @MarketingAgreedAt, @Now)
            RETURNING account_id
        )
        INSERT INTO account_identities (provider, provider_subject, account_id, credential_hash, credential_changed_at, last_used_at)
        SELECT @Provider, @GuestId, account_id, @CredentialHash, @Now, @Now
        FROM new_account
        RETURNING account_id
        """;

    private const string DeleteAccountSql = "DELETE FROM accounts WHERE account_id = @AccountId";

    private const string FindGuestSql = """
        SELECT i.account_id, i.credential_hash, a.status, a.suspended_until, a.deleted_at
        FROM account_identities AS i
        JOIN accounts AS a ON a.account_id = i.account_id
        WHERE i.provider = @Provider AND i.provider_subject = @GuestId
        """;

    // 데이터 변경 CTE는 RETURNING이 없어도 실행된다. 두 테이블 갱신을 한 번의 왕복으로 끝낸다.
    private const string RecordGuestLoginSql = """
        WITH touched_account AS (
            UPDATE accounts SET last_login_at = @Now WHERE account_id = @AccountId
        )
        UPDATE account_identities SET last_used_at = @Now
        WHERE provider = @Provider AND provider_subject = @GuestId
        """;

    private const short GuestProvider = (short)IdentityProvider.Guest;

    // DB 칼럼은 snake_case(account_id), C# 프로퍼티는 PascalCase(AccountId)다.
    // SQL마다 별칭을 다는 대신 Dapper가 밑줄을 무시하고 매칭하게 한다. 전역 설정이라 이 저장소를 처음 쓸 때 한 번만 켠다.
    static PostgresAccountRepository() => DefaultTypeMap.MatchNamesWithUnderscores = true;

    public async Task<long> CreateGuestAccountAsync(
        string guestId,
        string credentialHash,
        DateTimeOffset now,
        bool marketingAgreed,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var parameters = new
        {
            Now = now,
            MarketingAgreedAt = marketingAgreed ? now : (DateTimeOffset?)null,
            Provider = GuestProvider,
            GuestId = guestId,
            CredentialHash = credentialHash,
        };
        return await connection.ExecuteScalarAsync<long>(
            new CommandDefinition(CreateGuestSql, parameters, cancellationToken: cancellationToken));
    }

    public async Task DeleteUnusedAccountAsync(long accountId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            DeleteAccountSql, new { AccountId = accountId }, cancellationToken: cancellationToken));
    }

    public async Task<GuestIdentity?> FindGuestAsync(string guestId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var row = await connection.QuerySingleOrDefaultAsync<GuestIdentityRow>(
            new CommandDefinition(
                FindGuestSql,
                new { Provider = GuestProvider, GuestId = guestId },
                cancellationToken: cancellationToken));

        // 게스트 행은 CHECK 제약으로 credential_hash가 항상 있다. 그래도 없으면 로그인시킬 수 없으므로 없는 것으로 본다.
        if (row?.CredentialHash is null)
        {
            return null;
        }

        return new GuestIdentity(
            row.AccountId,
            row.CredentialHash,
            (AccountStatus)row.Status,
            ToUtcOffset(row.SuspendedUntil),
            ToUtcOffset(row.DeletedAt));
    }

    public async Task RecordGuestLoginAsync(
        long accountId, string guestId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            RecordGuestLoginSql,
            new { Now = now, AccountId = accountId, Provider = GuestProvider, GuestId = guestId },
            cancellationToken: cancellationToken));
    }

    // Npgsql은 timestamptz를 Kind=Utc인 DateTime으로 읽는다.
    private static DateTimeOffset? ToUtcOffset(DateTime? value) =>
        value is { } v ? new DateTimeOffset(DateTime.SpecifyKind(v, DateTimeKind.Utc)) : null;

    // Dapper 매핑 전용 행 타입. 도메인 타입(GuestIdentity)과 분리해 DB 표현(smallint, DateTime)이 밖으로 새지 않게 한다.
    private sealed class GuestIdentityRow
    {
        public long AccountId { get; init; }
        public string? CredentialHash { get; init; }
        public short Status { get; init; }
        public DateTime? SuspendedUntil { get; init; }
        public DateTime? DeletedAt { get; init; }
    }
}
