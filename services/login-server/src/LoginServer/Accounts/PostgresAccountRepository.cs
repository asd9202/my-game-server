using Dapper;
using Npgsql;

namespace MyGame.LoginServer.Accounts;

/// <summary>Npgsql + Dapper 기반 계정 저장소 (ADR 0004). SQL은 모두 파라미터 바인딩으로 실행한다 (AGENTS.md §5.1).</summary>
public sealed class PostgresAccountRepository(NpgsqlDataSource dataSource) : IAccountRepository
{
    // V0001에서 이름을 지정한 제약. 연동 충돌 종류를 이 이름으로 구분한다(ADR 0003).
    private const string IdentityPrimaryKey = "pk_account_identities";
    private const string AccountProviderUnique = "ux_account_identities_account_id_provider";

    // 계정 행과 로그인 수단 행을 문장 하나로 만든다. 데이터 변경 CTE도 한 문장이라 원자적으로 실행되므로
    // 명시적 트랜잭션 없이도 "계정만 생기고 로그인 수단은 없는" 상태가 남지 않는다(로그인 수단 INSERT가 PK 위반으로
    // 실패하면 계정 INSERT도 함께 취소된다).
    private const string CreateAccountSql = """
        WITH new_account AS (
            INSERT INTO accounts (terms_agreed_at, marketing_agreed_at, last_login_at)
            VALUES (@Now, @MarketingAgreedAt, @Now)
            RETURNING account_id
        )
        INSERT INTO account_identities (provider, provider_subject, account_id, credential_hash, credential_changed_at, last_used_at)
        SELECT @Provider, @Subject, account_id, @CredentialHash, @Now, @Now
        FROM new_account
        RETURNING account_id
        """;

    private const string DeleteAccountSql = "DELETE FROM accounts WHERE account_id = @AccountId";

    private const string FindIdentitySql = """
        SELECT i.account_id, i.credential_hash, i.failed_login_count, i.locked_until,
               a.status, a.suspended_until, a.deleted_at
        FROM account_identities AS i
        JOIN accounts AS a ON a.account_id = i.account_id
        WHERE i.provider = @Provider AND i.provider_subject = @Subject
        """;

    // 데이터 변경 CTE는 RETURNING이 없어도 실행된다. 두 테이블 갱신을 한 번의 왕복으로 끝낸다.
    private const string RecordLoginSql = """
        WITH touched_account AS (
            UPDATE accounts SET last_login_at = @Now WHERE account_id = @AccountId
        )
        UPDATE account_identities
        SET last_used_at = @Now, failed_login_count = 0, locked_until = NULL
        WHERE provider = @Provider AND provider_subject = @Subject
        """;

    // 읽고-더하고-쓰기를 애플리케이션에서 하면 동시 실패가 서로를 덮어써 횟수가 덜 올라간다.
    // UPDATE 한 문장 안에서 계산해 DB가 행 잠금으로 직렬화하게 한다. SET 절의 칼럼 참조는 모두 갱신 전 값이다.
    // 잠글 때 횟수를 0으로 되돌려, 잠금이 풀린 뒤에는 다시 maxFailedAttempts번의 기회를 준다.
    // 이미 잠긴 행은 갱신하지 않는다. 잠기기 직전에 동시에 들어온 오답들이 잠금 뒤에 기록되면서
    // 횟수를 0부터 다시 세고 locked_until을 계속 뒤로 미는 것을 막는다.
    private const string RecordFailedLoginSql = """
        UPDATE account_identities
        SET failed_login_count = CASE WHEN failed_login_count + 1 >= @MaxFailedAttempts THEN 0 ELSE failed_login_count + 1 END,
            locked_until = CASE WHEN failed_login_count + 1 >= @MaxFailedAttempts THEN @LockedUntil ELSE locked_until END
        WHERE provider = @Provider AND provider_subject = @Subject
          AND (locked_until IS NULL OR locked_until <= @Now)
        RETURNING failed_login_count = 0
        """;

    // 탈퇴했거나 로그인할 수 없는 상태(정지 중·차단)인 계정에는 연동하지 않는다. 제재 시 세션을 지우지 않으므로
    // 남은 세션으로 로그인 수단을 늘리지 못하게 한다. 조건(LoginFinalizer.CheckStatus와 같은 규칙)에 맞지 않으면 0행이 들어간다.
    private const string LinkIdentitySql = """
        INSERT INTO account_identities (provider, provider_subject, account_id, credential_hash, credential_changed_at)
        SELECT @Provider, @Subject, account_id, @CredentialHash, @Now
        FROM accounts
        WHERE account_id = @AccountId AND deleted_at IS NULL
          AND (status = 1 OR (status = 2 AND suspended_until <= @Now))
        """;

    // LinkIdentitySql이 실패하는 세 가지 조건을 한 번의 왕복으로 미리 본다. 계정 조건은 LinkIdentitySql과 같은 규칙이다.
    private const string CheckLinkSql = """
        SELECT
            EXISTS (
                SELECT 1 FROM accounts
                WHERE account_id = @AccountId AND deleted_at IS NULL
                  AND (status = 1 OR (status = 2 AND suspended_until <= @Now))
            ) AS is_account_linkable,
            EXISTS (
                SELECT 1 FROM account_identities WHERE account_id = @AccountId AND provider = @Provider
            ) AS has_provider,
            (SELECT account_id FROM account_identities WHERE provider = @Provider AND provider_subject = @Subject) AS subject_owner_id
        """;

    private const string FindIdentityOwnerSql = """
        SELECT account_id FROM account_identities WHERE provider = @Provider AND provider_subject = @Subject
        """;

    // DB 칼럼은 snake_case(account_id), C# 프로퍼티는 PascalCase(AccountId)다.
    // SQL마다 별칭을 다는 대신 Dapper가 밑줄을 무시하고 매칭하게 한다. 전역 설정이라 이 저장소를 처음 쓸 때 한 번만 켠다.
    static PostgresAccountRepository() => DefaultTypeMap.MatchNamesWithUnderscores = true;

    public async Task<long> CreateAccountWithIdentityAsync(
        IdentityProvider provider,
        string subject,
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
            Provider = (short)provider,
            Subject = subject,
            CredentialHash = credentialHash,
        };
        try
        {
            return await connection.ExecuteScalarAsync<long>(
                new CommandDefinition(CreateAccountSql, parameters, cancellationToken: cancellationToken));
        }
        catch (PostgresException ex) when (IsUniqueViolation(ex, IdentityPrimaryKey))
        {
            throw new DuplicateIdentityException(ex);
        }
    }

    public async Task DeleteUnusedAccountAsync(long accountId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            DeleteAccountSql, new { AccountId = accountId }, cancellationToken: cancellationToken));
    }

    public async Task<AccountIdentity?> FindIdentityAsync(
        IdentityProvider provider, string subject, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var row = await connection.QuerySingleOrDefaultAsync<AccountIdentityRow>(
            new CommandDefinition(
                FindIdentitySql,
                new { Provider = (short)provider, Subject = subject },
                cancellationToken: cancellationToken));

        // 서버가 직접 검증하는 수단(guest, password)은 CHECK 제약으로 credential_hash가 항상 있다.
        // 그래도 없으면 검증할 수 없으므로 로그인시키지 않도록 없는 것으로 본다.
        if (row?.CredentialHash is null)
        {
            return null;
        }

        return new AccountIdentity(
            row.AccountId,
            row.CredentialHash,
            row.FailedLoginCount,
            ToUtcOffset(row.LockedUntil),
            (AccountStatus)row.Status,
            ToUtcOffset(row.SuspendedUntil),
            ToUtcOffset(row.DeletedAt));
    }

    public async Task RecordLoginAsync(
        long accountId, IdentityProvider provider, string subject, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            RecordLoginSql,
            new { Now = now, AccountId = accountId, Provider = (short)provider, Subject = subject },
            cancellationToken: cancellationToken));
    }

    public async Task<bool> RecordFailedLoginAsync(
        IdentityProvider provider,
        string subject,
        int maxFailedAttempts,
        DateTimeOffset now,
        DateTimeOffset lockedUntil,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        // 행이 사라졌거나(그 사이 계정 삭제) 이미 잠겨 있으면 결과가 없다. 이번에 잠근 것이 아니므로 false.
        return await connection.ExecuteScalarAsync<bool?>(new CommandDefinition(
            RecordFailedLoginSql,
            new { Provider = (short)provider, Subject = subject, MaxFailedAttempts = maxFailedAttempts, Now = now, LockedUntil = lockedUntil },
            cancellationToken: cancellationToken)) ?? false;
    }

    public async Task<LinkIdentityResult> CheckLinkAsync(
        long accountId, IdentityProvider provider, string subject, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var row = await connection.QuerySingleAsync<LinkCheckRow>(new CommandDefinition(
            CheckLinkSql,
            new { AccountId = accountId, Provider = (short)provider, Subject = subject, Now = now },
            cancellationToken: cancellationToken));

        // 판정 순서를 LinkIdentityAsync와 맞춘다: 계정 조건(0행 삽입) → PK(아이디 소유자) → 계정별 수단 유니크.
        // 순서가 다르면 같은 요청이 사전 확인과 실제 연동에서 다른 에러 코드를 받을 수 있다.
        if (!row.IsAccountLinkable)
        {
            return LinkIdentityResult.AccountNotFound;
        }

        if (row.SubjectOwnerId is { } ownerId)
        {
            return ownerId == accountId ? LinkIdentityResult.ProviderAlreadyLinked : LinkIdentityResult.SubjectTaken;
        }

        return row.HasProvider ? LinkIdentityResult.ProviderAlreadyLinked : LinkIdentityResult.Linked;
    }

    public async Task<LinkIdentityResult> LinkIdentityAsync(
        long accountId,
        IdentityProvider provider,
        string subject,
        string credentialHash,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var parameters = new
        {
            AccountId = accountId,
            Provider = (short)provider,
            Subject = subject,
            CredentialHash = credentialHash,
            Now = now,
        };
        try
        {
            var inserted = await connection.ExecuteAsync(
                new CommandDefinition(LinkIdentitySql, parameters, cancellationToken: cancellationToken));
            return inserted == 1 ? LinkIdentityResult.Linked : LinkIdentityResult.AccountNotFound;
        }
        catch (PostgresException ex) when (IsUniqueViolation(ex, AccountProviderUnique))
        {
            return LinkIdentityResult.ProviderAlreadyLinked;
        }
        catch (PostgresException ex) when (IsUniqueViolation(ex, IdentityPrimaryKey))
        {
            // 두 제약을 모두 어기면(이 계정에 이미 같은 아이디가 연결됨) PostgreSQL은 먼저 검사한 PK 위반만 알려 준다.
            // 그 경우 "다른 계정에서 사용 중"이 아니라 "이미 연결됨"이 맞으므로 소유자를 확인한다.
            var owner = await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
                FindIdentityOwnerSql, new { Provider = (short)provider, Subject = subject }, cancellationToken: cancellationToken));
            return owner == accountId ? LinkIdentityResult.ProviderAlreadyLinked : LinkIdentityResult.SubjectTaken;
        }
    }

    private static bool IsUniqueViolation(PostgresException ex, string constraintName) =>
        ex.SqlState == PostgresErrorCodes.UniqueViolation && ex.ConstraintName == constraintName;

    // Npgsql은 timestamptz를 Kind=Utc인 DateTime으로 읽는다.
    private static DateTimeOffset? ToUtcOffset(DateTime? value) =>
        value is { } v ? new DateTimeOffset(DateTime.SpecifyKind(v, DateTimeKind.Utc)) : null;

    // Dapper 매핑 전용 행 타입. 도메인 타입(AccountIdentity)과 분리해 DB 표현(smallint, DateTime)이 밖으로 새지 않게 한다.
    private sealed class AccountIdentityRow
    {
        public long AccountId { get; init; }
        public string? CredentialHash { get; init; }
        public int FailedLoginCount { get; init; }
        public DateTime? LockedUntil { get; init; }
        public short Status { get; init; }
        public DateTime? SuspendedUntil { get; init; }
        public DateTime? DeletedAt { get; init; }
    }

    private sealed class LinkCheckRow
    {
        public bool IsAccountLinkable { get; init; }
        public bool HasProvider { get; init; }
        public long? SubjectOwnerId { get; init; }
    }
}
