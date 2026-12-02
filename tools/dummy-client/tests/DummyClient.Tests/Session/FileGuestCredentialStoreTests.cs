using MyGame.DummyClient.Session;

namespace MyGame.DummyClient.Tests.Session;

public sealed class FileGuestCredentialStoreTests : IDisposable
{
    private static readonly Uri _localServer = new("http://localhost:5080/");
    private static readonly Uri _otherServer = new("http://localhost:6080/");

    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"dummy-client-tests-{Guid.NewGuid():N}");
    private readonly string _filePath;

    public FileGuestCredentialStoreTests()
    {
        // 아직 없는 하위 디렉터리를 가리켜 디렉터리 생성까지 검증한다.
        _filePath = Path.Combine(_directory, "nested", "guest-credentials.json");
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task MissingFile_FindsNothing()
    {
        var store = new FileGuestCredentialStore(_filePath, _localServer);

        Assert.Null(await store.FindAsync("default", Ct));
        Assert.False(await store.RemoveAsync("default", Ct));
        Assert.False(File.Exists(_filePath));
    }

    [Fact]
    public async Task SavedCredential_IsReadByNewInstance()
    {
        var credential = new GuestCredential("guest-1", "secret-1");
        await new FileGuestCredentialStore(_filePath, _localServer).SaveAsync("default", credential, Ct);

        // 프로그램을 다시 실행한 상황: 새 인스턴스가 파일에서 읽는다. 주소 표기가 조금 달라도 같은 서버로 본다.
        var reopened = new FileGuestCredentialStore(_filePath, new Uri("http://localhost:5080"));

        Assert.Equal(credential, await reopened.FindAsync("default", Ct));
    }

    // 한 호스트에서 경로로 환경을 나누는 경우(리버스 프록시) 경로가 다르면 다른 서버다. 끝 '/'와 쿼리는 같은 서버로 본다.
    [Fact]
    public async Task ServersWithDifferentPaths_AreSeparated_ButTrailingSlashAndQueryAreIgnored()
    {
        var dev = new FileGuestCredentialStore(_filePath, new Uri("http://localhost:5080/dev/"));
        var qa = new FileGuestCredentialStore(_filePath, new Uri("http://localhost:5080/qa/"));
        await dev.SaveAsync("default", new GuestCredential("guest-dev", "secret-dev"), Ct);

        Assert.Null(await qa.FindAsync("default", Ct));
        Assert.Null(await new FileGuestCredentialStore(_filePath, _localServer).FindAsync("default", Ct));

        var sameDev = new FileGuestCredentialStore(_filePath, new Uri("http://localhost:5080/dev?x=1"));
        Assert.Equal("guest-dev", (await sameDev.FindAsync("default", Ct))!.GuestId);
    }

    [Fact]
    public async Task Credentials_AreSeparatedByProfileAndServer()
    {
        var local = new FileGuestCredentialStore(_filePath, _localServer);
        var other = new FileGuestCredentialStore(_filePath, _otherServer);
        await local.SaveAsync("alice", new GuestCredential("guest-a", "secret-a"), Ct);
        await local.SaveAsync("bob", new GuestCredential("guest-b", "secret-b"), Ct);
        await other.SaveAsync("alice", new GuestCredential("guest-x", "secret-x"), Ct);

        Assert.Equal("guest-a", (await local.FindAsync("alice", Ct))!.GuestId);
        Assert.Equal("guest-b", (await local.FindAsync("bob", Ct))!.GuestId);
        Assert.Equal("guest-x", (await other.FindAsync("alice", Ct))!.GuestId);
        Assert.Null(await other.FindAsync("bob", Ct));
    }

    [Fact]
    public async Task Remove_DeletesOnlyThatProfile()
    {
        var store = new FileGuestCredentialStore(_filePath, _localServer);
        await store.SaveAsync("alice", new GuestCredential("guest-a", "secret-a"), Ct);
        await store.SaveAsync("bob", new GuestCredential("guest-b", "secret-b"), Ct);

        Assert.True(await store.RemoveAsync("alice", Ct));

        Assert.Null(await store.FindAsync("alice", Ct));
        Assert.NotNull(await store.FindAsync("bob", Ct));
    }

    [Fact]
    public async Task SavedFile_IsReadableOnlyByOwner_OnUnix()
    {
        // Windows에는 Unix 파일 권한이 없어 검사할 대상이 없다. 개발 환경(macOS)과 컨테이너(Linux)에서는 실행된다.
        // 분석기(CA1416)는 Assert.SkipWhen의 의미를 모르므로 아래 호출을 플랫폼 검사 if로 한 번 더 감싼다.
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix 파일 권한은 Windows에 없다.");

        await new FileGuestCredentialStore(_filePath, _localServer).SaveAsync("default", new GuestCredential("g", "s"), Ct);

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(_filePath));
        }
    }
}
