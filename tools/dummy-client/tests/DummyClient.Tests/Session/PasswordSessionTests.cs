using System.Net;
using MyGame.DummyClient.Network;
using MyGame.DummyClient.Session;
using MyGame.DummyClient.Tests.Support;
using MyGame.Protocol.Common.V1;

namespace MyGame.DummyClient.Tests.Session;

/// <summary>ClientSession의 아이디/비밀번호 로그인·연동 기능.</summary>
public sealed class PasswordSessionTests : IDisposable
{
    private readonly FakeLoginServer _server = new();
    private readonly HttpClient _http;
    private readonly ClientSession _session;

    public PasswordSessionTests()
    {
        _http = _server.CreateClient();
        _session = new ClientSession(
            new LoginApiClient(_http), new InMemoryGuestCredentialStore(), "tester", new FixedTimeProvider(FakeLoginServer.SessionExpiresAt.AddHours(-1)));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _http.Dispose();
        _server.Dispose();
    }

    [Fact]
    public async Task FirstPasswordLogin_CreatesAccount_ThenRelogsIntoSameAccount()
    {
        var created = await _session.LoginWithPasswordAsync("alice", "password-1", new PasswordLoginOptions(AgreeMarketing: true), Ct);
        var again = await _session.LoginWithPasswordAsync("alice", "password-1", new PasswordLoginOptions(), Ct);

        Assert.True(created.IsSuccess);
        Assert.True(created.IsNewAccount);
        Assert.Equal(LoginMethod.Password, created.Session.Method);
        Assert.True(again.IsSuccess);
        Assert.False(again.IsNewAccount);
        Assert.Same(again.Session, _session.Auth);
        Assert.Equal(_server.AccountIdOf(created.Session.SessionToken), _server.AccountIdOf(again.Session.SessionToken));

        var request = _server.Requests[0].PasswordLogin;
        Assert.NotNull(request);
        Assert.True(request.AgreeTerms);
        Assert.True(request.AgreeMarketing);
    }

    [Fact]
    public async Task WrongPassword_FailsAndDropsPreviousSession()
    {
        await _session.LoginWithPasswordAsync("alice", "password-1", new PasswordLoginOptions(), Ct);

        var outcome = await _session.LoginWithPasswordAsync("alice", "wrong", new PasswordLoginOptions(), Ct);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(new LoginApiFailure(HttpStatusCode.Unauthorized, ErrorCode.InvalidCredentials), outcome.Failure);
        Assert.Null(_session.Auth);
    }

    [Fact]
    public async Task LinkPassword_SendsBearerToken_AndPasswordLoginReachesSameAccount()
    {
        var guest = await _session.LoginAsGuestAsync(new GuestLoginOptions(), Ct);

        var failure = await _session.LinkPasswordAsync("alice", "password-1", Ct);

        Assert.Null(failure);
        var linkRequest = _server.Requests.Single(r => r.Path == LoginApiPaths.LinkPassword);
        Assert.Equal($"Bearer {guest.Session!.SessionToken}", linkRequest.Authorization);
        // 연동은 현재 세션을 바꾸지 않는다.
        Assert.Same(guest.Session, _session.Auth);

        var login = await _session.LoginWithPasswordAsync("alice", "password-1", new PasswordLoginOptions(), Ct);
        Assert.False(login.IsNewAccount);
        Assert.Equal(_server.AccountIdOf(guest.Session.SessionToken), _server.AccountIdOf(login.Session!.SessionToken));
    }

    [Fact]
    public async Task LinkPassword_WhenNotLoggedIn_ThrowsWithoutRequest()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => _session.LinkPasswordAsync("alice", "password-1", Ct));

        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task OtherRequests_DoNotSendAuthorizationHeader()
    {
        await _session.LoginAsGuestAsync(new GuestLoginOptions(), Ct);
        await _session.LinkPasswordAsync("alice", "password-1", Ct);
        await _session.LoginWithPasswordAsync("alice", "password-1", new PasswordLoginOptions(), Ct);

        // 세션 토큰은 연동 요청에만 실린다. HttpClient 기본 헤더에 남아 다른 요청에 섞이면 안 된다.
        Assert.All(_server.Requests.Where(r => r.Path != LoginApiPaths.LinkPassword), r => Assert.Null(r.Authorization));
    }
}
