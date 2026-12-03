using System.Net;
using MyGame.LoginServer.Accounts;
using MyGame.LoginServer.Sessions;
using MyGame.Protocol.Common.V1;
using MyGame.Protocol.Login.V1;
using Npgsql;
using static MyGame.LoginServer.Tests.Support.ProtobufHttp;

namespace MyGame.LoginServer.Tests.Integration;

/// <summary>실제 PostgreSQL·Valkey 컨테이너에 대해 게스트 로그인 전체 흐름을 검증한다.</summary>
[Trait("Category", "Integration")]
public sealed class GuestLoginIntegrationTests(DataStoreLoginServerFactory factory)
    : IClassFixture<DataStoreLoginServerFactory>
{
    private const string GuestPath = "/v1/auth/guest";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NewGuest_CreatesAccountRowsAndSessionKey()
    {
        using var client = factory.CreateClient();

        var created = await CreateGuestAsync(client);

        Assert.True(created.IsNewAccount);
        Assert.Equal("localhost:7000", created.GatewayEndpoint);

        await using var db = await OpenDbAsync();
        await using var query = new NpgsqlCommand(
            """
            SELECT i.account_id, i.credential_hash, a.marketing_agreed_at IS NULL, a.terms_agreed_at IS NOT NULL
            FROM account_identities AS i JOIN accounts AS a ON a.account_id = i.account_id
            WHERE i.provider = 2 AND i.provider_subject = @guest_id
            """,
            db);
        query.Parameters.AddWithValue("guest_id", created.GuestId);
        await using var reader = await query.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        var accountId = reader.GetInt64(0);
        var credentialHash = reader.GetString(1);
        Assert.StartsWith("sha256:", credentialHash);
        Assert.DoesNotContain(created.GuestSecret, credentialHash);
        Assert.True(reader.GetBoolean(2));
        Assert.True(reader.GetBoolean(3));

        await using var valkey = await factory.ConnectValkeyAsync();
        var key = SessionKeys.For(created.SessionToken);
        Assert.Equal(accountId, (long)await valkey.GetDatabase().StringGetAsync(key));
        var ttl = await valkey.GetDatabase().KeyTimeToLiveAsync(key);
        Assert.NotNull(ttl);
        // 요청 처리·조회 사이에 흐른 시간만큼 줄어 있을 수 있으므로 여유(30초)를 둔다.
        var configuredTtl = TimeSpan.FromSeconds(DataStoreLoginServerFactory.SessionTtlSeconds);
        Assert.InRange(ttl.Value, configuredTtl - TimeSpan.FromSeconds(30), configuredTtl);
    }

    [Fact]
    public async Task ExistingGuest_LogsInWithNewToken()
    {
        using var client = factory.CreateClient();
        var created = await CreateGuestAsync(client);
        // 계정 생성 때도 두 시각이 채워지므로, 과거 값으로 되돌려 두어야 재로그인이 실제로 갱신했는지 확인할 수 있다.
        var past = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
        await using (var db = await OpenDbAsync())
        {
            await using var reset = new NpgsqlCommand(
                """
                WITH reset_identity AS (
                    UPDATE account_identities SET last_used_at = @past
                    WHERE provider = 2 AND provider_subject = @guest_id
                    RETURNING account_id
                )
                UPDATE accounts SET last_login_at = @past
                WHERE account_id = (SELECT account_id FROM reset_identity)
                """,
                db);
            reset.Parameters.AddWithValue("past", past);
            reset.Parameters.AddWithValue("guest_id", created.GuestId);
            Assert.Equal(1, await reset.ExecuteNonQueryAsync(Ct));
        }

        using var response = await client.PostAsync(
            GuestPath,
            ToContent(new GuestLoginRequest { GuestId = created.GuestId, GuestSecret = created.GuestSecret }),
            Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = await ReadAsync<GuestLoginResponse>(response, Ct);
        Assert.False(login.IsNewAccount);
        Assert.Equal(created.GuestId, login.GuestId);
        Assert.Empty(login.GuestSecret);
        Assert.NotEqual(created.SessionToken, login.SessionToken);

        await using var check = await OpenDbAsync();
        await using var query = new NpgsqlCommand(
            """
            SELECT i.last_used_at > @past AND a.last_login_at > @past
            FROM account_identities AS i JOIN accounts AS a ON a.account_id = i.account_id
            WHERE i.provider = 2 AND i.provider_subject = @guest_id
            """,
            check);
        query.Parameters.AddWithValue("past", past);
        query.Parameters.AddWithValue("guest_id", created.GuestId);
        Assert.Equal(true, await query.ExecuteScalarAsync(Ct));
    }

    [Fact]
    public async Task DeleteUnusedAccount_RemovesAccountAndIdentity()
    {
        using var client = factory.CreateClient();
        var created = await CreateGuestAsync(client);
        await using var dataSource = NpgsqlDataSource.Create(factory.PostgresConnectionString);
        var repository = new PostgresAccountRepository(dataSource);
        var identity = await repository.FindIdentityAsync(IdentityProvider.Guest, created.GuestId, Ct);
        Assert.NotNull(identity);

        await repository.DeleteUnusedAccountAsync(identity.AccountId, Ct);

        // 로그인 수단은 FK ON DELETE CASCADE로 함께 지워져야 한다.
        Assert.Null(await repository.FindIdentityAsync(IdentityProvider.Guest, created.GuestId, Ct));
    }

    [Fact]
    public async Task WrongSecret_Returns401()
    {
        using var client = factory.CreateClient();
        var created = await CreateGuestAsync(client);

        using var response = await client.PostAsync(
            GuestPath,
            ToContent(new GuestLoginRequest { GuestId = created.GuestId, GuestSecret = "wrong" }),
            Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(ErrorCode.InvalidCredentials, (await ReadAsync<ErrorResponse>(response, Ct)).Code);
    }

    [Fact]
    public async Task BannedAccount_Returns403()
    {
        using var client = factory.CreateClient();
        var created = await CreateGuestAsync(client);
        await using (var db = await OpenDbAsync())
        {
            await using var ban = new NpgsqlCommand(
                """
                UPDATE accounts SET status = 3
                WHERE account_id = (SELECT account_id FROM account_identities WHERE provider = 2 AND provider_subject = @guest_id)
                """,
                db);
            ban.Parameters.AddWithValue("guest_id", created.GuestId);
            await ban.ExecuteNonQueryAsync(Ct);
        }

        using var response = await client.PostAsync(
            GuestPath,
            ToContent(new GuestLoginRequest { GuestId = created.GuestId, GuestSecret = created.GuestSecret }),
            Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(ErrorCode.AccountBanned, (await ReadAsync<ErrorResponse>(response, Ct)).Code);
    }

    private static async Task<GuestLoginResponse> CreateGuestAsync(HttpClient client)
    {
        using var response = await client.PostAsync(GuestPath, ToContent(new GuestLoginRequest { AgreeTerms = true }), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadAsync<GuestLoginResponse>(response, Ct);
    }

    private async Task<NpgsqlConnection> OpenDbAsync()
    {
        var connection = new NpgsqlConnection(factory.PostgresConnectionString);
        await connection.OpenAsync(Ct);
        return connection;
    }
}
