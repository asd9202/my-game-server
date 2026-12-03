using System.Net;
using System.Net.Http.Headers;
using MyGame.LoginServer.Accounts;
using MyGame.LoginServer.Sessions;
using MyGame.Protocol.Common.V1;
using MyGame.Protocol.Login.V1;
using Npgsql;
using static MyGame.LoginServer.Tests.Support.ProtobufHttp;

namespace MyGame.LoginServer.Tests.Integration;

/// <summary>실제 PostgreSQL·Valkey 컨테이너에 대해 아이디/비밀번호 로그인·연동 전체 흐름을 검증한다.</summary>
[Trait("Category", "Integration")]
public sealed class PasswordLoginIntegrationTests(DataStoreLoginServerFactory factory)
    : IClassFixture<DataStoreLoginServerFactory>
{
    private const string PasswordPath = "/v1/auth/password";
    private const string GuestPath = "/v1/auth/guest";
    private const string LinkPath = "/v1/auth/link/password";
    private const string Password = "correct-password";
    // config/local의 PasswordLogin:MaxFailedAttempts.
    private const int MaxFailedAttempts = 5;

    private static int _usernameSeq;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NewUsername_CreatesAccount_ThenSameCredentialsLogIntoSameAccount()
    {
        using var client = factory.CreateClient();
        var username = NewUsername();

        var created = await PostLoginAsync(client, username, Password, agreeTerms: true);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var first = await ReadAsync<PasswordLoginResponse>(created, Ct);
        Assert.True(first.IsNewAccount);

        // 대문자로 입력해도 같은 아이디로 처리된다.
        using var again = await PostLoginAsync(client, username.ToUpperInvariant(), Password);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var second = await ReadAsync<PasswordLoginResponse>(again, Ct);
        Assert.False(second.IsNewAccount);

        Assert.Equal(await AccountIdOfSessionAsync(first.SessionToken), await AccountIdOfSessionAsync(second.SessionToken));

        await using var db = await OpenDbAsync();
        await using var query = new NpgsqlCommand(
            "SELECT credential_hash FROM account_identities WHERE provider = 1 AND provider_subject = @username", db);
        query.Parameters.AddWithValue("username", username);
        var hash = (string?)await query.ExecuteScalarAsync(Ct);
        Assert.StartsWith("$argon2id$", hash);
    }

    [Fact]
    public async Task NewUsername_WithoutTerms_Returns400AndCreatesNothing()
    {
        using var client = factory.CreateClient();
        var username = NewUsername();

        using var response = await PostLoginAsync(client, username, Password);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCode.TermsNotAgreed, (await ReadAsync<ErrorResponse>(response, Ct)).Code);
        Assert.Null(await FindIdentityAsync(username));
    }

    [Fact]
    public async Task RepeatedWrongPasswords_LockIdentity_EvenForCorrectPassword()
    {
        using var client = factory.CreateClient();
        var username = NewUsername();
        (await PostLoginAsync(client, username, Password, agreeTerms: true)).Dispose();

        for (var i = 0; i < MaxFailedAttempts; i++)
        {
            using var wrong = await PostLoginAsync(client, username, "wrong-password");
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        }

        using var locked = await PostLoginAsync(client, username, Password);

        Assert.Equal(HttpStatusCode.Forbidden, locked.StatusCode);
        Assert.Equal(ErrorCode.IdentityLocked, (await ReadAsync<ErrorResponse>(locked, Ct)).Code);
        var identity = await FindIdentityAsync(username);
        Assert.NotNull(identity?.LockedUntil);
        Assert.Equal(0, identity.FailedLoginCount);
    }

    [Fact]
    public async Task FailureRecordedWhileLocked_DoesNotExtendOrResetLock()
    {
        using var client = factory.CreateClient();
        var username = NewUsername();
        (await PostLoginAsync(client, username, Password, agreeTerms: true)).Dispose();
        for (var i = 0; i < MaxFailedAttempts; i++)
        {
            (await PostLoginAsync(client, username, "wrong-password")).Dispose();
        }

        var locked = await FindIdentityAsync(username);
        Assert.NotNull(locked?.LockedUntil);

        // 잠기기 직전에 조회를 마친 동시 요청이 잠금 뒤에 오답을 기록하는 상황.
        await using var dataSource = NpgsqlDataSource.Create(factory.PostgresConnectionString);
        var repository = new PostgresAccountRepository(dataSource);
        var lockedNow = await repository.RecordFailedLoginAsync(
            IdentityProvider.Password, username, 1, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(1), Ct);

        Assert.False(lockedNow);
        var after = await FindIdentityAsync(username);
        Assert.Equal(locked.LockedUntil, after?.LockedUntil);
        Assert.Equal(0, after?.FailedLoginCount);
    }

    [Fact]
    public async Task ExpiredLock_AllowsLoginAgain()
    {
        using var client = factory.CreateClient();
        var username = NewUsername();
        (await PostLoginAsync(client, username, Password, agreeTerms: true)).Dispose();
        await ExecuteAsync(
            "UPDATE account_identities SET locked_until = now() - interval '1 minute' WHERE provider = 1 AND provider_subject = @subject",
            username);

        using var wrong = await PostLoginAsync(client, username, "wrong-password");
        Assert.Equal(1, (await FindIdentityAsync(username))?.FailedLoginCount);
        using var ok = await PostLoginAsync(client, username, Password);

        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Null((await FindIdentityAsync(username))?.LockedUntil);
    }

    [Fact]
    public async Task LinkFromBannedAccountSession_Returns401()
    {
        using var client = factory.CreateClient();
        var guest = await CreateGuestAsync(client);
        await ExecuteAsync(
            """
            UPDATE accounts SET status = 3
            WHERE account_id = (SELECT account_id FROM account_identities WHERE provider = 2 AND provider_subject = @subject)
            """,
            guest.GuestId);

        using var link = await PostLinkAsync(client, guest.SessionToken, NewUsername(), Password);

        Assert.Equal(HttpStatusCode.Unauthorized, link.StatusCode);
        Assert.Equal(ErrorCode.Unauthenticated, (await ReadAsync<ErrorResponse>(link, Ct)).Code);
    }

    [Fact]
    public async Task SuccessfulLogin_ResetsFailureCount()
    {
        using var client = factory.CreateClient();
        var username = NewUsername();
        (await PostLoginAsync(client, username, Password, agreeTerms: true)).Dispose();
        (await PostLoginAsync(client, username, "wrong-password")).Dispose();
        Assert.Equal(1, (await FindIdentityAsync(username))?.FailedLoginCount);

        (await PostLoginAsync(client, username, Password)).Dispose();

        Assert.Equal(0, (await FindIdentityAsync(username))?.FailedLoginCount);
    }

    [Fact]
    public async Task GuestLinksPassword_ThenPasswordLoginReachesGuestAccount()
    {
        using var client = factory.CreateClient();
        var guest = await CreateGuestAsync(client);
        var username = NewUsername();

        using var link = await PostLinkAsync(client, guest.SessionToken, username, Password);
        Assert.Equal(HttpStatusCode.OK, link.StatusCode);

        using var login = await PostLoginAsync(client, username, Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var response = await ReadAsync<PasswordLoginResponse>(login, Ct);
        Assert.False(response.IsNewAccount);
        Assert.Equal(await AccountIdOfSessionAsync(guest.SessionToken), await AccountIdOfSessionAsync(response.SessionToken));
    }

    [Fact]
    public async Task LinkUsernameOwnedByAnotherAccount_Returns409IdentityAlreadyLinked()
    {
        using var client = factory.CreateClient();
        var username = NewUsername();
        (await PostLoginAsync(client, username, Password, agreeTerms: true)).Dispose();
        var guest = await CreateGuestAsync(client);

        using var link = await PostLinkAsync(client, guest.SessionToken, username, "another-password");

        Assert.Equal(HttpStatusCode.Conflict, link.StatusCode);
        Assert.Equal(ErrorCode.IdentityAlreadyLinked, (await ReadAsync<ErrorResponse>(link, Ct)).Code);
    }

    [Fact]
    public async Task SecondPasswordLinkOnSameAccount_Returns409ProviderAlreadyLinked()
    {
        using var client = factory.CreateClient();
        var guest = await CreateGuestAsync(client);
        var first = NewUsername();
        (await PostLinkAsync(client, guest.SessionToken, first, Password)).Dispose();

        using var otherName = await PostLinkAsync(client, guest.SessionToken, NewUsername(), Password);
        // 같은 아이디를 다시 연동해도 "다른 계정에서 사용 중"이 아니라 "이미 연결됨"이어야 한다.
        using var sameName = await PostLinkAsync(client, guest.SessionToken, first, Password);

        Assert.Equal(HttpStatusCode.Conflict, otherName.StatusCode);
        Assert.Equal(ErrorCode.ProviderAlreadyLinked, (await ReadAsync<ErrorResponse>(otherName, Ct)).Code);
        Assert.Equal(HttpStatusCode.Conflict, sameName.StatusCode);
        Assert.Equal(ErrorCode.ProviderAlreadyLinked, (await ReadAsync<ErrorResponse>(sameName, Ct)).Code);
    }

    [Fact]
    public async Task LinkWithDeletedAccountSession_Returns401()
    {
        using var client = factory.CreateClient();
        var guest = await CreateGuestAsync(client);
        await using (var db = await OpenDbAsync())
        {
            await using var softDelete = new NpgsqlCommand(
                """
                UPDATE accounts SET deleted_at = now()
                WHERE account_id = (SELECT account_id FROM account_identities WHERE provider = 2 AND provider_subject = @guest_id)
                """,
                db);
            softDelete.Parameters.AddWithValue("guest_id", guest.GuestId);
            await softDelete.ExecuteNonQueryAsync(Ct);
        }

        using var link = await PostLinkAsync(client, guest.SessionToken, NewUsername(), Password);

        Assert.Equal(HttpStatusCode.Unauthorized, link.StatusCode);
        Assert.Equal(ErrorCode.Unauthenticated, (await ReadAsync<ErrorResponse>(link, Ct)).Code);
    }

    // 테스트 클래스는 컨테이너를 공유하므로 테스트마다 겹치지 않는 아이디를 쓴다.
    private static string NewUsername() => $"user_{Interlocked.Increment(ref _usernameSeq):D4}";

    private static Task<HttpResponseMessage> PostLoginAsync(
        HttpClient client, string username, string password, bool agreeTerms = false) =>
        client.PostAsync(
            PasswordPath,
            ToContent(new PasswordLoginRequest { Username = username, Password = password, AgreeTerms = agreeTerms }),
            Ct);

    private static async Task<HttpResponseMessage> PostLinkAsync(HttpClient client, string sessionToken, string username, string password)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, LinkPath)
        {
            Content = ToContent(new LinkPasswordRequest { Username = username, Password = password }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", sessionToken);
        return await client.SendAsync(request, Ct);
    }

    private static async Task<GuestLoginResponse> CreateGuestAsync(HttpClient client)
    {
        using var response = await client.PostAsync(GuestPath, ToContent(new GuestLoginRequest { AgreeTerms = true }), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadAsync<GuestLoginResponse>(response, Ct);
    }

    private async Task<long> AccountIdOfSessionAsync(string token)
    {
        await using var valkey = await factory.ConnectValkeyAsync();
        return (long)await valkey.GetDatabase().StringGetAsync(SessionKeys.For(token));
    }

    private async Task<AccountIdentity?> FindIdentityAsync(string username)
    {
        await using var dataSource = NpgsqlDataSource.Create(factory.PostgresConnectionString);
        return await new PostgresAccountRepository(dataSource).FindIdentityAsync(IdentityProvider.Password, username, Ct);
    }

    private async Task ExecuteAsync(string sql, string subject)
    {
        await using var db = await OpenDbAsync();
        await using var command = new NpgsqlCommand(sql, db);
        command.Parameters.AddWithValue("subject", subject);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    private async Task<NpgsqlConnection> OpenDbAsync()
    {
        var connection = new NpgsqlConnection(factory.PostgresConnectionString);
        await connection.OpenAsync(Ct);
        return connection;
    }
}
