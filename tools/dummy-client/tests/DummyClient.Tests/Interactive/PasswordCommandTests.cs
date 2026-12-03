using MyGame.DummyClient.Interactive;
using MyGame.DummyClient.Network;
using MyGame.DummyClient.Session;
using MyGame.DummyClient.Tests.Support;

namespace MyGame.DummyClient.Tests.Interactive;

/// <summary><c>login password</c>, <c>link password</c> 명령. 비밀번호는 스크립트에서 명령 다음 줄로 입력한다.</summary>
public sealed class PasswordCommandTests : IDisposable
{
    private const string Password = "pass-word-123";

    private readonly FakeLoginServer _server = new();
    private readonly HttpClient _http;
    private readonly ClientSession _session;

    public PasswordCommandTests()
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

    private async Task<string> RunAsync(params string[] lines)
    {
        using var output = new StringWriter();
        using var input = new StringReader(string.Join('\n', lines));
        var shell = new InteractiveShell(CommandRegistry.CreateDefault(), new CommandContext(_session, output, new LineSecretPrompt(input)), input);
        await shell.RunAsync(Ct);
        return output.ToString();
    }

    [Fact]
    public async Task LoginPassword_CreatesThenRelogs_WithoutEchoingSecrets()
    {
        var output = await RunAsync("login password alice", Password, "logout", "login password alice", Password, "status", "exit");

        Assert.Contains("새 계정 생성 + 로그인 성공 (Password)", output, StringComparison.Ordinal);
        Assert.Contains("로그인 성공 (Password)", output, StringComparison.Ordinal);
        Assert.Contains("로그인됨 (Password)", output, StringComparison.Ordinal);
        // 비밀번호·세션 토큰은 화면에 나오면 안 된다(AGENTS.md §4.3).
        Assert.DoesNotContain(Password, output, StringComparison.Ordinal);
        Assert.All(_server.IssuedTokens, token => Assert.DoesNotContain(token, output, StringComparison.Ordinal));
    }

    [Fact]
    public async Task LoginPasswordNoTerms_ShowsHint()
    {
        var output = await RunAsync("login password alice --no-terms", Password, "exit");

        Assert.Contains("TermsNotAgreed", output, StringComparison.Ordinal);
        Assert.Contains("약관 동의가 필요합니다", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoginPasswordLocked_ShowsHint()
    {
        _server.NextResponse = () => FakeLoginServer.Error(System.Net.HttpStatusCode.Forbidden, MyGame.Protocol.Common.V1.ErrorCode.IdentityLocked);

        var output = await RunAsync("login password alice", Password, "exit");

        Assert.Contains("HTTP 403 Forbidden, IdentityLocked", output, StringComparison.Ordinal);
        Assert.Contains("잠시 잠겼습니다", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("login password")]
    [InlineData("login password --marketing")]
    [InlineData("link password")]
    public async Task MissingUsername_IsRejectedWithoutRequest(string command)
    {
        var output = await RunAsync(command, "exit");

        Assert.Contains("아이디를 입력하세요.", output, StringComparison.Ordinal);
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task UnknownFlag_IsRejectedWithoutRequest()
    {
        var output = await RunAsync("login password alice --new", "exit");

        Assert.Contains("알 수 없는 인자: --new", output, StringComparison.Ordinal);
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task LinkPassword_WithoutLogin_TellsToLogInFirst()
    {
        var output = await RunAsync("link password alice", "exit");

        Assert.Contains("먼저 로그인하세요", output, StringComparison.Ordinal);
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task GuestLinksPassword_ThenLoginPasswordReachesSameAccount()
    {
        var output = await RunAsync(
            "login guest", "link password alice", Password, "logout", "login password alice", Password, "exit");

        Assert.Contains("연동 성공", output, StringComparison.Ordinal);
        Assert.DoesNotContain(Password, output, StringComparison.Ordinal);
        var tokens = _server.IssuedTokens;
        Assert.Equal(2, tokens.Count);
        Assert.Equal(_server.AccountIdOf(tokens[0]), _server.AccountIdOf(tokens[1]));
    }

    [Fact]
    public async Task LinkPassword_TakenUsername_ShowsConflictHint()
    {
        var output = await RunAsync(
            "login password alice", Password, "login guest", "link password alice", "other-pass-1", "exit");

        Assert.Contains("연동 실패: HTTP 409 Conflict, IdentityAlreadyLinked", output, StringComparison.Ordinal);
        Assert.Contains("이미 다른 계정에 연결되어", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LinkPassword_SessionExpiresWhilePrompting_TellsToLogInAgainWithoutCrashing()
    {
        var clock = new ManualTimeProvider(FakeLoginServer.SessionExpiresAt.AddHours(-1));
        var session = new ClientSession(new LoginApiClient(_http), new InMemoryGuestCredentialStore(), "tester", clock);
        using var output = new StringWriter();
        using var input = new StringReader(string.Join('\n', "login guest", "link password alice", Password, "status", "exit"));
        // 비밀번호를 입력하는 동안 세션 만료 시각이 지나간 상황을 만든다.
        var prompt = new ClockAdvancingSecretPrompt(new LineSecretPrompt(input), clock, FakeLoginServer.SessionExpiresAt.AddSeconds(1));
        var shell = new InteractiveShell(CommandRegistry.CreateDefault(), new CommandContext(session, output, prompt), input);

        await shell.RunAsync(Ct);

        var text = output.ToString();
        Assert.Contains("먼저 로그인하세요", text, StringComparison.Ordinal);
        // 셸이 끝나지 않고 다음 명령(status)까지 실행했는지 확인한다.
        Assert.Contains("세션 만료됨", text, StringComparison.Ordinal);
        Assert.DoesNotContain(_server.Requests, r => r.Path == LoginApiPaths.LinkPassword);
    }

    [Fact]
    public async Task PasswordInputEnds_CancelsWithoutRequest()
    {
        var output = await RunAsync("login password alice");

        Assert.Contains("비밀번호를 입력받지 못해 취소했습니다.", output, StringComparison.Ordinal);
        Assert.Empty(_server.Requests);
    }
}
