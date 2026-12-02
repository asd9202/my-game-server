using System.Net;
using MyGame.DummyClient.Network;
using MyGame.DummyClient.Scenarios;
using MyGame.DummyClient.Tests.Support;
using MyGame.Protocol.Common.V1;

namespace MyGame.DummyClient.Tests.Scenarios;

public sealed class GuestLoginScenarioTests : IDisposable
{
    private readonly FakeLoginServer _server = new();
    private readonly HttpClient _http;
    private readonly StringWriter _output = new();
    private readonly ScenarioRunner _runner;

    public GuestLoginScenarioTests()
    {
        _http = _server.CreateClient();
        _runner = new ScenarioRunner(new LoginApiClient(_http), TimeProvider.System, _output);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _http.Dispose();
        _server.Dispose();
        _output.Dispose();
    }

    [Fact]
    public async Task EachBot_CreatesGuest_ThenRelogsInWithIt()
    {
        var succeeded = await _runner.RunAsync(new GuestLoginScenario(), count: 3, concurrency: 2, Ct);

        Assert.True(succeeded);
        Assert.Equal(3, _server.GuestCount);
        Assert.Equal(6, _server.Requests.Count);
        // 재로그인 요청 3건은 각자 만든 게스트 ID로 보냈어야 한다.
        var relogins = _server.Requests.Select(r => r.GuestLogin!).Where(r => r.GuestId.Length > 0).Select(r => r.GuestId);
        Assert.Equal(["guest-1", "guest-2", "guest-3"], relogins.Order());

        var output = _output.ToString();
        Assert.Contains($"{GuestLoginScenario.CreateStep}: 성공 3/3", output, StringComparison.Ordinal);
        Assert.Contains($"{GuestLoginScenario.ReloginStep}: 성공 3/3", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FailedCreate_SkipsRelogin_AndReportsReason()
    {
        _server.NextResponse = () => FakeLoginServer.Error(HttpStatusCode.TooManyRequests, ErrorCode.RateLimited);

        var succeeded = await _runner.RunAsync(new GuestLoginScenario(), count: 1, concurrency: 1, Ct);

        Assert.False(succeeded);
        Assert.Single(_server.Requests);
        var output = _output.ToString();
        Assert.Contains($"{GuestLoginScenario.CreateStep}: 성공 0/1", output, StringComparison.Ordinal);
        Assert.Contains("실패 1건: HTTP 429 TooManyRequests, RateLimited", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NetworkError_IsRecordedAsFailure_NotThrown()
    {
        _server.NextResponse = () => throw new HttpRequestException("connection refused", null, HttpStatusCode.ServiceUnavailable);

        var succeeded = await _runner.RunAsync(new GuestLoginScenario(), count: 1, concurrency: 1, Ct);

        Assert.False(succeeded);
        Assert.Contains("실패 1건: 연결 실패", _output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Catalog_FindsScenarioByName()
    {
        Assert.IsType<GuestLoginScenario>(ScenarioCatalog.Find("GUEST-LOGIN"));
        Assert.Null(ScenarioCatalog.Find("nope"));
    }
}
