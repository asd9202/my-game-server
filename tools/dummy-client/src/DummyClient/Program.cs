using MyGame.DummyClient;
using MyGame.DummyClient.Interactive;
using MyGame.DummyClient.Network;
using MyGame.DummyClient.Scenarios;
using MyGame.DummyClient.Session;

// 종료 코드: 0 성공, 1 시나리오 실패, 2 잘못된 인자.
const int ExitSuccess = 0;
const int ExitScenarioFailed = 1;
const int ExitUsageError = 2;

if (!AppOptions.TryParse(args, out var options, out var error))
{
    await Console.Error.WriteLineAsync(error);
    await Console.Error.WriteLineAsync(AppOptions.Usage);
    return ExitUsageError;
}

if (options.ShowHelp)
{
    Console.WriteLine(AppOptions.Usage);
    return ExitSuccess;
}

if (options.ListScenarios)
{
    foreach (var scenario in ScenarioCatalog.All)
    {
        Console.WriteLine($"  {scenario.Name}: {scenario.Description}");
    }

    return ExitSuccess;
}

using var httpClient = LoginApiClient.CreateHttpClient(options.LoginUrl, TimeSpan.FromSeconds(options.TimeoutSeconds));
var loginApi = new LoginApiClient(httpClient);

if (options.Scenario is { } scenarioName)
{
    var scenario = ScenarioCatalog.Find(scenarioName);
    if (scenario is null)
    {
        await Console.Error.WriteLineAsync($"알 수 없는 시나리오: {scenarioName} (--list-scenarios로 목록 확인)");
        return ExitUsageError;
    }

    // 시나리오 도중 Ctrl+C를 누르면 프로세스를 바로 죽이지 않고 진행 중인 요청을 취소한다(끝난 단계까지 요약을 출력하기 위해).
    // 취소가 끝나지 않을 때 빠져나갈 수 있도록 두 번째 Ctrl+C는 그대로 프로그램을 끝낸다.
    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) =>
    {
        if (cts.IsCancellationRequested)
        {
            return;
        }

        e.Cancel = true;
        Console.Error.WriteLine("취소하는 중입니다. 강제로 끝내려면 Ctrl+C를 한 번 더 누르세요.");
        cts.Cancel();
    };

    var runner = new ScenarioRunner(loginApi, TimeProvider.System, Console.Out);
    try
    {
        return await runner.RunAsync(scenario, options.Count, options.Concurrency, cts.Token) ? ExitSuccess : ExitScenarioFailed;
    }
    catch (OperationCanceledException) when (cts.IsCancellationRequested)
    {
        await Console.Error.WriteLineAsync("취소되었습니다.");
        return ExitScenarioFailed;
    }
}

var credentialsFile = options.CredentialsFile ?? FileGuestCredentialStore.DefaultFilePath;
var credentials = new FileGuestCredentialStore(credentialsFile, options.LoginUrl);
var session = new ClientSession(loginApi, credentials, options.Profile, TimeProvider.System);

Console.WriteLine($"로그인 서버: {options.LoginUrl}");
Console.WriteLine($"게스트 자격 증명 파일: {credentialsFile}");

var shell = new InteractiveShell(CommandRegistry.CreateDefault(), new CommandContext(session, Console.Out, new ConsoleSecretPrompt(Console.Out)), Console.In);

// 명령 실행 중 Ctrl+C는 그 명령만 취소하고 셸로 돌아온다(저장 도중 종료돼 비밀값을 잃지 않게).
// 입력을 기다리는 중이거나, 이미 취소를 요청했는데 또 누르면 평소처럼 프로그램을 끝낸다(비밀값 저장 중이면 끝날 때까지 미룸).
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = shell.CancelRunningCommand();
    if (e.Cancel)
    {
        Console.Error.WriteLine(session.IsSavingCredential
            ? "새 게스트 자격 증명을 저장하는 중입니다. 저장이 끝나면 셸로 돌아옵니다."
            : "명령을 취소하는 중입니다. 강제로 끝내려면 Ctrl+C를 한 번 더 누르세요.");
    }
};

await shell.RunAsync(CancellationToken.None);
return ExitSuccess;
