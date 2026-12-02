using System.Net;
using MyGame.DummyClient.Interactive;
using MyGame.DummyClient.Network;
using MyGame.DummyClient.Session;
using MyGame.DummyClient.Tests.Support;

namespace MyGame.DummyClient.Tests.Interactive;

/// <summary>입력 스크립트를 문자열로 넣어 대화형 모드를 끝까지 실행하고 출력을 검사한다.</summary>
public sealed class InteractiveShellTests : IDisposable
{
    private const string Profile = "tester";

    private readonly FakeLoginServer _server = new();
    private readonly HttpClient _http;
    private readonly InMemoryGuestCredentialStore _store = new();
    private readonly ClientSession _session;

    public InteractiveShellTests()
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

    private async Task<string> RunAsync(params string[] lines)
    {
        using var output = new StringWriter();
        using var input = new StringReader(string.Join('\n', lines));
        var shell = new InteractiveShell(CommandRegistry.CreateDefault(), new CommandContext(_session, output), input);
        await shell.RunAsync(Ct);
        return output.ToString();
    }

    [Fact]
    public async Task LoginGuest_ThenStatus_ShowsSessionWithoutToken()
    {
        var output = await RunAsync("login guest", "status", "exit");

        Assert.Contains("새 계정 생성 + 로그인 성공 (Guest)", output, StringComparison.Ordinal);
        Assert.Contains("게스트 ID: guest-1", output, StringComparison.Ordinal);
        Assert.Contains("로그인됨 (Guest)", output, StringComparison.Ordinal);
        Assert.Contains($"게이트웨이: {FakeLoginServer.GatewayEndpoint}", output, StringComparison.Ordinal);

        // 세션 토큰과 게스트 비밀값은 화면에 나오면 안 된다(AGENTS.md §4.3).
        var token = Assert.Single(_server.IssuedTokens);
        Assert.DoesNotContain(token, output, StringComparison.Ordinal);
        var stored = await _store.FindAsync(Profile, Ct);
        Assert.DoesNotContain(stored!.GuestSecret, output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoginGuestTwice_SecondTimeRelogsIn()
    {
        var output = await RunAsync("login guest", "login guest");

        Assert.Contains("저장된 게스트(guest-1)로 재로그인합니다.", output, StringComparison.Ordinal);
        Assert.Equal(1, _server.GuestCount);
    }

    [Fact]
    public async Task CreationFlagsOnRelogin_AreReportedAsIgnored()
    {
        var output = await RunAsync("login guest", "login guest --marketing");

        Assert.Contains("새 게스트를 만들 때만 적용됩니다", output, StringComparison.Ordinal);
        Assert.False(_server.Requests[^1].GuestLogin!.AgreeMarketing);
    }

    [Fact]
    public async Task LoginGuestNoTerms_ShowsServerRejection()
    {
        var output = await RunAsync("login guest --no-terms");

        Assert.Contains("로그인 실패: HTTP 400 BadRequest, TermsNotAgreed", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnknownFlag_IsRejectedWithoutSendingRequest()
    {
        var output = await RunAsync("login guest --nwe");

        Assert.Contains("알 수 없는 인자: --nwe", output, StringComparison.Ordinal);
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task UnknownCommand_PointsToHelp()
    {
        var output = await RunAsync("login facebook");

        Assert.Contains("알 수 없는 명령: login facebook", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GuestForget_RemovesStoredCredential()
    {
        var output = await RunAsync("login guest", "guest forget", "guest show");

        Assert.Contains("게스트 자격 증명을 지웠습니다.", output, StringComparison.Ordinal);
        Assert.Contains("저장된 게스트가 없습니다.", output, StringComparison.Ordinal);
        Assert.Null(await _store.FindAsync(Profile, Ct));
    }

    [Fact]
    public async Task NetworkError_IsReported_AndShellContinues()
    {
        _server.NextResponse = () => throw new HttpRequestException("connection refused");

        var output = await RunAsync("login guest", "status");

        Assert.Contains("서버에 연결하지 못했습니다: connection refused", output, StringComparison.Ordinal);
        Assert.Contains("로그인하지 않음", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ServerErrorWithoutBody_ShowsStatusOnly()
    {
        _server.NextResponse = () => new HttpResponseMessage(HttpStatusCode.InternalServerError);

        var output = await RunAsync("login guest");

        Assert.Contains("로그인 실패: HTTP 500 InternalServerError", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Help_ListsEveryRegisteredCommand()
    {
        var output = await RunAsync("help");

        foreach (var command in CommandRegistry.CreateDefault().Commands)
        {
            Assert.Contains(command.Name, output, StringComparison.Ordinal);
        }
    }
}
