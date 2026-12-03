using MyGame.DummyClient.Interactive;
using MyGame.DummyClient.Network;
using MyGame.DummyClient.Session;
using MyGame.DummyClient.Tests.Support;

namespace MyGame.DummyClient.Tests.Session;

/// <summary>자격 증명 파일을 읽거나 쓰지 못할 때도 대화형 모드가 죽지 않고, 무엇이 잘못됐는지 알려 주는지 검증한다.</summary>
public sealed class CredentialFailureTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"dummy-client-tests-{Guid.NewGuid():N}");
    private readonly string _filePath;
    private readonly FakeLoginServer _server = new();
    private readonly HttpClient _http;

    public CredentialFailureTests()
    {
        Directory.CreateDirectory(_directory);
        _filePath = Path.Combine(_directory, "guest-credentials.json");
        _http = _server.CreateClient();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _http.Dispose();
        _server.Dispose();
        Directory.Delete(_directory, recursive: true);
    }

    private async Task<string> RunShellAsync(IGuestCredentialStore store, params string[] lines)
    {
        var session = new ClientSession(new LoginApiClient(_http), store, "default", TimeProvider.System);
        using var output = new StringWriter();
        using var input = new StringReader(string.Join('\n', lines));
        await new InteractiveShell(CommandRegistry.CreateDefault(), new CommandContext(session, output, new LineSecretPrompt(input)), input).RunAsync(Ct);
        return output.ToString();
    }

    [Fact]
    public async Task CorruptFile_IsReportedWithPath_NotOverwritten_AndShellContinues()
    {
        await File.WriteAllTextAsync(_filePath, "{ not json", Ct);
        var store = new FileGuestCredentialStore(_filePath, FakeLoginServer.BaseAddress);

        var output = await RunShellAsync(store, "guest show", "login guest", "status");

        Assert.Contains($"자격 증명 파일을 읽을 수 없습니다: {_filePath}", output, StringComparison.Ordinal);
        Assert.Contains("로그인하지 않음", output, StringComparison.Ordinal);
        // 읽지 못한 파일 때문에 계정을 만들지 않고, 파일도 덮어쓰지 않는다(사용자가 고치거나 지울 수 있게).
        Assert.Equal(0, _server.GuestCount);
        Assert.Equal("{ not json", await File.ReadAllTextAsync(_filePath, Ct));
    }

    // JSON 문법은 맞지만 값이 비어 있는 파일(손으로 고치다 생길 수 있다). 예전에는 NullReferenceException으로 셸이 죽었다.
    [Theory]
    [InlineData("null")]
    [InlineData("""{ "servers": null }""")]
    [InlineData("""{ "servers": { "http://login.test": null } }""")]
    public async Task FileWithMissingStructure_IsReportedWithPath_AndShellContinues(string content)
    {
        await File.WriteAllTextAsync(_filePath, content, Ct);
        var store = new FileGuestCredentialStore(_filePath, FakeLoginServer.BaseAddress);

        var output = await RunShellAsync(store, "guest show", "login guest", "guest forget", "status");

        Assert.Contains($"자격 증명 파일을 읽을 수 없습니다: {_filePath}", output, StringComparison.Ordinal);
        Assert.Contains("로그인하지 않음", output, StringComparison.Ordinal);
        Assert.Empty(_server.Requests);
        Assert.Equal(content, await File.ReadAllTextAsync(_filePath, Ct));
    }

    // 현재 프로필의 항목이 비어 있으면 그 사실을 알리고, 'guest forget'으로 지운 뒤 새 게스트를 만들 수 있어야 한다.
    [Theory]
    [InlineData("""{ "servers": { "http://login.test": { "default": null } } }""")]
    [InlineData("""{ "servers": { "http://login.test": { "default": { "guestId": "guest-1" } } } }""")]
    public async Task InvalidEntryForCurrentProfile_IsReported_AndCanBeForgotten(string content)
    {
        await File.WriteAllTextAsync(_filePath, content, Ct);
        var store = new FileGuestCredentialStore(_filePath, FakeLoginServer.BaseAddress);

        var output = await RunShellAsync(store, "login guest", "guest forget", "login guest");

        Assert.Contains($"자격 증명 파일을 읽을 수 없습니다: {_filePath}", output, StringComparison.Ordinal);
        Assert.Contains("guest forget", output, StringComparison.Ordinal);
        Assert.Contains("게스트 자격 증명을 지웠습니다.", output, StringComparison.Ordinal);
        Assert.Contains("새 계정 생성 + 로그인 성공", output, StringComparison.Ordinal);
        Assert.Single(_server.Requests);
        Assert.NotNull(await store.FindAsync("default", Ct));
    }

    // 다른 프로필의 항목이 잘못돼도 현재 프로필은 그대로 쓸 수 있고, 그 항목은 손대지 않는다.
    [Fact]
    public async Task InvalidEntryForOtherProfile_DoesNotBlockCurrentProfile()
    {
        await File.WriteAllTextAsync(_filePath, """{ "servers": { "http://login.test": { "alice": { "guestId": "" } } } }""", Ct);
        var store = new FileGuestCredentialStore(_filePath, FakeLoginServer.BaseAddress);

        var output = await RunShellAsync(store, "login guest", "guest show");

        Assert.DoesNotContain("자격 증명 파일", output, StringComparison.Ordinal);
        Assert.Contains("게스트 ID: guest-1", output, StringComparison.Ordinal);
        await Assert.ThrowsAsync<InvalidDataException>(
            () => new FileGuestCredentialStore(_filePath, FakeLoginServer.BaseAddress).FindAsync("alice", Ct));
    }

    [Fact]
    public async Task SaveFailureAfterCreate_KeepsSession_AndWarnsThatSecretIsLost()
    {
        var output = await RunShellAsync(new FailingSaveStore(), "login guest", "status");

        Assert.Contains("게스트 계정(guest-1)은 만들어졌지만 자격 증명을 저장하지 못했습니다", output, StringComparison.Ordinal);
        // 세션은 이미 받았으므로 이번 실행 동안은 로그인 상태로 쓸 수 있다.
        Assert.Contains("로그인됨 (Guest)", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveFailure_DoesNotLeakSecretInMessage()
    {
        var store = new FailingSaveStore();
        var session = new ClientSession(new LoginApiClient(_http), store, "default", TimeProvider.System);

        var ex = await Assert.ThrowsAsync<GuestCredentialSaveException>(
            () => session.LoginAsGuestAsync(new GuestLoginOptions(), Ct));

        Assert.Equal("guest-1", ex.GuestId);
        Assert.DoesNotContain("secret-", ex.ToString(), StringComparison.Ordinal);
        Assert.NotNull(session.Auth);
    }

    private sealed class FailingSaveStore : IGuestCredentialStore
    {
        public Task<GuestCredential?> FindAsync(string profile, CancellationToken cancellationToken) =>
            Task.FromResult<GuestCredential?>(null);

        public Task SaveAsync(string profile, GuestCredential credential, CancellationToken cancellationToken) =>
            throw new IOException("disk full");

        public Task<bool> RemoveAsync(string profile, CancellationToken cancellationToken) => Task.FromResult(false);
    }
}
