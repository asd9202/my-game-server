using System.Net;
using MyGame.DummyClient.Network;
using MyGame.DummyClient.Scenarios;
using MyGame.DummyClient.Tests.Support;
using MyGame.Protocol.Common.V1;
using MyGame.Protocol.Login.V1;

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
    public async Task CreateResponseThatIsNotNewAccount_IsRecordedAsFailure()
    {
        _server.NextResponse = () => FakeLoginServer.Ok(new GuestLoginResponse
        {
            SessionToken = "token-x",
            SessionExpiresAtUnixMs = FakeLoginServer.SessionExpiresAt.ToUnixTimeMilliseconds(),
            GatewayEndpoint = FakeLoginServer.GatewayEndpoint,
            GuestId = "guest-x",
            IsNewAccount = false,
        });

        var succeeded = await _runner.RunAsync(new GuestLoginScenario(), count: 1, concurrency: 1, Ct);

        Assert.False(succeeded);
        Assert.Single(_server.Requests);
        var output = _output.ToString();
        Assert.Contains($"{GuestLoginScenario.CreateStep}: 성공 0/1", output, StringComparison.Ordinal);
        Assert.Contains($"실패 1건: {GuestLoginScenario.NotCreatedReason}", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancel_PrintsSummaryOfFinishedSteps_ThenThrows(bool failsWithHttpError)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var requests = 0;
        _server.Intercept = () =>
        {
            // 두 번째 요청(첫 봇의 재로그인)이 들어오는 순간 취소한다. 첫 봇의 생성 단계는 이미 기록된 상태다.
            if (Interlocked.Increment(ref requests) == 2)
            {
                cts.Cancel();
                if (failsWithHttpError)
                {
                    // 실제 소켓 통신 중 취소되면 HttpClient가 이 예외를 던지기도 한다. 연결 실패로 집계되면 안 된다.
                    throw new HttpRequestException("An error occurred while sending the request.");
                }

                cts.Token.ThrowIfCancellationRequested();
            }
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _runner.RunAsync(new GuestLoginScenario(), count: 5, concurrency: 1, cts.Token));

        var output = _output.ToString();
        Assert.Contains("취소됨", output, StringComparison.Ordinal);
        Assert.Contains($"{GuestLoginScenario.CreateStep}: 성공 1/1", output, StringComparison.Ordinal);
        Assert.DoesNotContain("연결 실패", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Catalog_FindsScenarioByName()
    {
        Assert.IsType<GuestLoginScenario>(ScenarioCatalog.Find("GUEST-LOGIN"));
        Assert.Null(ScenarioCatalog.Find("nope"));
    }
}
