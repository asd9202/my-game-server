using MyGame.DummyClient.Session;

namespace MyGame.DummyClient.Scenarios;

/// <summary>
/// 게스트 신규 생성 → 받은 자격 증명으로 재로그인. 게스트 로그인의 두 경로를 모두 지난다.
/// 봇 하나당 로그인 요청 2회를 보내므로, 로그인 서버의 IP별 레이트 리밋(config의 <c>RateLimiting:Login</c>)을 넘기지 않게 봇 수를 정한다.
/// </summary>
public sealed class GuestLoginScenario : IScenario
{
    public const string CreateStep = "guest:create";
    public const string ReloginStep = "guest:relogin";
    public const string NotCreatedReason = "성공 응답이지만 새 계정이 아님";
    public const string UnexpectedlyCreatedReason = "재로그인인데 새 계정으로 응답";

    public string Name => "guest-login";

    public string Description => "새 게스트 생성 후 같은 게스트로 재로그인 (봇당 요청 2회)";

    public async Task RunAsync(ClientSession session, ScenarioRecorder recorder, CancellationToken cancellationToken)
    {
        var created = await recorder.MeasureAsync(
            CreateStep,
            () => session.LoginAsGuestAsync(new GuestLoginOptions(CreateNew: true), cancellationToken),
            cancellationToken,
            outcome => outcome.IsNewAccount ? null : NotCreatedReason);
        if (created is null)
        {
            return;
        }

        await recorder.MeasureAsync(
            ReloginStep,
            () => session.LoginAsGuestAsync(new GuestLoginOptions(), cancellationToken),
            cancellationToken,
            outcome => outcome.IsNewAccount ? UnexpectedlyCreatedReason : null);
    }
}
