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
        var shell = new InteractiveShell(CommandRegistry.CreateDefault(), new CommandContext(_session, output, new LineSecretPrompt(input)), input);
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

    // 인자를 받지 않는 명령도 모르는 인자는 거부한다. 무시하면 'guest forget --dry-run'이 실제로 지워 버린다.
    [Fact]
    public async Task ArgumentToArgumentlessCommand_IsRejected_WithoutRunningIt()
    {
        var output = await RunAsync("login guest", "guest forget --dry-run", "logout now", "status");

        Assert.Contains("알 수 없는 인자: --dry-run", output, StringComparison.Ordinal);
        Assert.Contains("알 수 없는 인자: now", output, StringComparison.Ordinal);
        Assert.NotNull(await _store.FindAsync(Profile, Ct));
        Assert.Contains("로그인됨 (Guest)", output, StringComparison.Ordinal);
    }

    // 실제 소켓 통신 중 취소되면 HttpClient가 HttpRequestException을 던지기도 한다. 이것도 연결 실패가 아니라 취소로 보여야 한다.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelRunningCommand_StopsOnlyThatCommand_AndShellContinues(bool failsWithHttpError)
    {
        var registry = CommandRegistry.CreateDefault();
        var blocking = new BlockingCommand(failsWithHttpError);
        registry.Register(blocking);
        using var output = new StringWriter();
        using var input = new StringReader("block\nstatus");
        var shell = new InteractiveShell(registry, new CommandContext(_session, output, new LineSecretPrompt(input)), input);

        // 입력을 기다리는 중(실행 중인 명령 없음)에는 취소할 것이 없다 → Ctrl+C가 프로그램을 끝낸다.
        Assert.False(shell.CancelRunningCommand());

        var run = shell.RunAsync(Ct);
        await blocking.Started.Task.WaitAsync(Ct);
        Assert.True(shell.CancelRunningCommand());
        await run;

        var text = output.ToString();
        Assert.Contains("명령을 취소했습니다.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("서버에 연결하지 못했습니다", text, StringComparison.Ordinal);
        Assert.Contains("로그인하지 않음", text, StringComparison.Ordinal);
        Assert.False(shell.CancelRunningCommand());
    }

    // 취소가 끝나지 않을 때 빠져나갈 수 있도록, 이미 취소를 요청한 뒤의 Ctrl+C는 false(= 프로그램 종료)를 돌려준다.
    [Fact]
    public async Task SecondCancel_WhileCommandStillRunning_ReturnsFalse()
    {
        var registry = CommandRegistry.CreateDefault();
        var stubborn = new IgnoresCancellationCommand();
        registry.Register(stubborn);
        using var output = new StringWriter();
        using var input = new StringReader("stubborn");
        var shell = new InteractiveShell(registry, new CommandContext(_session, output, new LineSecretPrompt(input)), input);

        var run = shell.RunAsync(Ct);
        await stubborn.Started.Task.WaitAsync(Ct);

        Assert.True(shell.CancelRunningCommand());
        Assert.False(shell.CancelRunningCommand());

        stubborn.Release.SetResult();
        await run;
    }

    // 새 게스트를 저장하는 도중 Ctrl+C를 연타해도 강제 종료(false)하지 않고 저장이 끝날 때까지 미룬다. 끝나면 결과가 그대로 나온다.
    [Fact]
    public async Task RepeatedCancelWhileSavingCredential_IsDeferredUntilSaved()
    {
        var store = new BlockingSaveStore();
        var session = new ClientSession(new LoginApiClient(_http), store, Profile, TimeProvider.System);
        using var output = new StringWriter();
        using var input = new StringReader("login guest");
        var shell = new InteractiveShell(CommandRegistry.CreateDefault(), new CommandContext(session, output, new LineSecretPrompt(input)), input);

        var run = shell.RunAsync(Ct);
        await store.SaveStarted.Task.WaitAsync(Ct);

        Assert.True(session.IsSavingCredential);
        Assert.True(shell.CancelRunningCommand());
        Assert.True(shell.CancelRunningCommand());

        store.ReleaseSave.SetResult();
        await run;

        Assert.False(session.IsSavingCredential);
        Assert.False(shell.CancelRunningCommand());
        var text = output.ToString();
        Assert.Contains("게스트 ID: guest-1", text, StringComparison.Ordinal);
        Assert.NotNull(await store.FindAsync(Profile, Ct));
    }

    // 로그인·저장이 끝난 뒤 들어온 Ctrl+C 때문에 성공 결과가 "취소"로 보이면 안 된다.
    [Fact]
    public async Task CancelAfterGuestSaved_StillReportsSuccessAndGuestId()
    {
        var store = new CancelOnSaveStore();
        var session = new ClientSession(new LoginApiClient(_http), store, Profile, TimeProvider.System);
        using var output = new StringWriter();
        using var input = new StringReader("login guest");
        var shell = new InteractiveShell(CommandRegistry.CreateDefault(), new CommandContext(session, output, new LineSecretPrompt(input)), input);
        store.OnSaved = () => shell.CancelRunningCommand();

        await shell.RunAsync(Ct);

        var text = output.ToString();
        Assert.Contains("새 계정 생성 + 로그인 성공", text, StringComparison.Ordinal);
        Assert.Contains("게스트 ID: guest-1", text, StringComparison.Ordinal);
        Assert.DoesNotContain("명령을 취소했습니다.", text, StringComparison.Ordinal);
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

    private sealed class BlockingCommand(bool failsWithHttpError) : ICommand
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string Name => "block";

        public string Usage => "";

        public string Description => "취소될 때까지 기다리는 테스트용 명령";

        public async Task ExecuteAsync(CommandContext context, IReadOnlyList<string> args, CancellationToken cancellationToken)
        {
            Started.SetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException) when (failsWithHttpError)
            {
                throw new HttpRequestException("An error occurred while sending the request.");
            }
        }
    }

    private sealed class IgnoresCancellationCommand : ICommand
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string Name => "stubborn";

        public string Usage => "";

        public string Description => "취소를 무시하고 Release까지 기다리는 테스트용 명령";

        public async Task ExecuteAsync(CommandContext context, IReadOnlyList<string> args, CancellationToken cancellationToken)
        {
            Started.SetResult();
            await Release.Task;
        }
    }

    // 저장 직후 Ctrl+C가 들어온 상황을 흉내 낸다. 이후의 파일 읽기는 취소된 토큰을 받으면 예외를 던진다.
    private sealed class CancelOnSaveStore : IGuestCredentialStore
    {
        private readonly InMemoryGuestCredentialStore _inner = new();

        public Action? OnSaved { get; set; }

        public Task<GuestCredential?> FindAsync(string profile, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return _inner.FindAsync(profile, cancellationToken);
        }

        public async Task SaveAsync(string profile, GuestCredential credential, CancellationToken cancellationToken)
        {
            await _inner.SaveAsync(profile, credential, cancellationToken);
            OnSaved?.Invoke();
        }

        public Task<bool> RemoveAsync(string profile, CancellationToken cancellationToken) => _inner.RemoveAsync(profile, cancellationToken);
    }

    // 저장을 ReleaseSave가 끝날 때까지 붙잡아 "저장 중" 상태를 만든다.
    private sealed class BlockingSaveStore : IGuestCredentialStore
    {
        private readonly InMemoryGuestCredentialStore _inner = new();

        public TaskCompletionSource SaveStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource ReleaseSave { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<GuestCredential?> FindAsync(string profile, CancellationToken cancellationToken) => _inner.FindAsync(profile, cancellationToken);

        public async Task SaveAsync(string profile, GuestCredential credential, CancellationToken cancellationToken)
        {
            SaveStarted.SetResult();
            await ReleaseSave.Task;
            await _inner.SaveAsync(profile, credential, cancellationToken);
        }

        public Task<bool> RemoveAsync(string profile, CancellationToken cancellationToken) => _inner.RemoveAsync(profile, cancellationToken);
    }
}
