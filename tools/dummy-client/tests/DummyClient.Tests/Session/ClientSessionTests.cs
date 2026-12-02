using System.Net;
using MyGame.DummyClient.Network;
using MyGame.DummyClient.Session;
using MyGame.DummyClient.Tests.Support;
using MyGame.Protocol.Common.V1;

namespace MyGame.DummyClient.Tests.Session;

public sealed class ClientSessionTests : IDisposable
{
    private const string Profile = "tester";

    private readonly FakeLoginServer _server = new();
    private readonly HttpClient _http;
    private readonly InMemoryGuestCredentialStore _store = new();
    private readonly ClientSession _session;

    public ClientSessionTests()
    {
        _http = _server.CreateClient();
        _session = new ClientSession(new LoginApiClient(_http), _store, Profile, new FixedTimeProvider(FakeLoginServer.SessionExpiresAt.AddHours(-1)));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _http.Dispose();
        _server.Dispose();
    }

    [Fact]
    public async Task FirstGuestLogin_CreatesAccount_SavesCredential_AndHoldsSession()
    {
        var outcome = await _session.LoginAsGuestAsync(new GuestLoginOptions(), Ct);

        Assert.True(outcome.IsSuccess);
        Assert.True(outcome.IsNewAccount);
        Assert.Equal(LoginMethod.Guest, outcome.Session.Method);
        Assert.Equal(FakeLoginServer.SessionExpiresAt, outcome.Session.ExpiresAt);
        Assert.Equal(FakeLoginServer.GatewayEndpoint, outcome.Session.GatewayEndpoint);
        Assert.Same(outcome.Session, _session.Auth);
        Assert.True(_session.IsLoggedIn);

        var stored = await _store.FindAsync(Profile, Ct);
        Assert.NotNull(stored);
        Assert.Equal("guest-1", stored.GuestId);
        Assert.Equal(1, _server.GuestCount);
    }

    [Fact]
    public async Task SecondGuestLogin_ReusesStoredCredential()
    {
        await _session.LoginAsGuestAsync(new GuestLoginOptions(), Ct);
        var stored = await _store.FindAsync(Profile, Ct);

        var outcome = await _session.LoginAsGuestAsync(new GuestLoginOptions(), Ct);

        Assert.True(outcome.IsSuccess);
        Assert.False(outcome.IsNewAccount);
        Assert.Equal(1, _server.GuestCount);
        var relogin = _server.Requests[^1].GuestLogin!;
        Assert.Equal(stored!.GuestId, relogin.GuestId);
        Assert.Equal(stored.GuestSecret, relogin.GuestSecret);
    }

    [Fact]
    public async Task CreateNew_IgnoresStoredCredential_AndOverwritesIt()
    {
        await _session.LoginAsGuestAsync(new GuestLoginOptions(), Ct);

        var outcome = await _session.LoginAsGuestAsync(new GuestLoginOptions(CreateNew: true), Ct);

        Assert.True(outcome.IsNewAccount);
        Assert.Equal(2, _server.GuestCount);
        Assert.Equal("guest-2", (await _store.FindAsync(Profile, Ct))!.GuestId);
    }

    [Fact]
    public async Task TermsNotAgreed_FailsWithoutSavingOrLoggingIn()
    {
        var outcome = await _session.LoginAsGuestAsync(new GuestLoginOptions(AgreeTerms: false), Ct);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(new LoginApiFailure(HttpStatusCode.BadRequest, ErrorCode.TermsNotAgreed), outcome.Failure);
        Assert.Null(_session.Auth);
        Assert.Null(await _store.FindAsync(Profile, Ct));
    }

    [Fact]
    public async Task InvalidStoredCredential_Fails_AndKeepsCredentialForUserToDecide()
    {
        var unknown = new GuestCredential("guest-unknown", "secret-unknown");
        await _store.SaveAsync(Profile, unknown, Ct);

        var outcome = await _session.LoginAsGuestAsync(new GuestLoginOptions(), Ct);

        Assert.Equal(ErrorCode.InvalidCredentials, outcome.Failure!.ErrorCode);
        Assert.Equal(unknown, await _store.FindAsync(Profile, Ct));
    }

    // 실패한 로그인 뒤에 이전 계정의 세션이 "로그인됨"으로 남아 있으면 테스트 결과를 오해하게 된다.
    [Fact]
    public async Task FailedLogin_ClearsPreviousSession()
    {
        await _session.LoginAsGuestAsync(new GuestLoginOptions(), Ct);
        Assert.True(_session.IsLoggedIn);

        var outcome = await _session.LoginAsGuestAsync(new GuestLoginOptions(CreateNew: true, AgreeTerms: false), Ct);

        Assert.False(outcome.IsSuccess);
        Assert.Null(_session.Auth);
        Assert.False(_session.IsLoggedIn);
    }

    [Fact]
    public async Task NetworkErrorDuringLogin_ClearsPreviousSession()
    {
        await _session.LoginAsGuestAsync(new GuestLoginOptions(), Ct);
        _server.NextResponse = () => throw new HttpRequestException("connection refused");

        await Assert.ThrowsAsync<HttpRequestException>(() => _session.LoginAsGuestAsync(new GuestLoginOptions(), Ct));

        Assert.Null(_session.Auth);
    }

    [Fact]
    public async Task Logout_ClearsLocalSession_ButKeepsCredential()
    {
        await _session.LoginAsGuestAsync(new GuestLoginOptions(), Ct);

        _session.Logout();

        Assert.Null(_session.Auth);
        Assert.False(_session.IsLoggedIn);
        Assert.NotNull(await _store.FindAsync(Profile, Ct));
    }

    [Fact]
    public async Task ExpiredSession_IsNotLoggedIn()
    {
        var session = new ClientSession(
            new LoginApiClient(_http), _store, Profile, new FixedTimeProvider(FakeLoginServer.SessionExpiresAt.AddSeconds(1)));

        await session.LoginAsGuestAsync(new GuestLoginOptions(), Ct);

        Assert.NotNull(session.Auth);
        Assert.False(session.IsLoggedIn);
    }

    [Fact]
    public void ToString_DoesNotExposeSecrets()
    {
        var auth = new AuthSession(LoginMethod.Guest, "token-should-not-leak", FakeLoginServer.SessionExpiresAt, "localhost:7000");
        var credential = new GuestCredential("guest-1", "secret-should-not-leak");

        Assert.DoesNotContain("token-should-not-leak", auth.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("secret-should-not-leak", credential.ToString(), StringComparison.Ordinal);
        Assert.Contains("guest-1", credential.ToString(), StringComparison.Ordinal);
    }
}
