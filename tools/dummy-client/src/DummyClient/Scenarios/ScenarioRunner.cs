using System.Globalization;
using MyGame.DummyClient.Network;
using MyGame.DummyClient.Session;

namespace MyGame.DummyClient.Scenarios;

/// <summary>
/// 시나리오를 봇 <c>count</c>개로 실행한다. 동시에 도는 봇은 <c>concurrency</c>개까지다.
/// </summary>
/// <remarks>
/// 봇은 메모리 보관소(<see cref="InMemoryGuestCredentialStore"/>)를 쓴다. 대화형 모드가 쓰는 자격 증명 파일에
/// 일회용 봇 게스트가 쌓이지 않게 하기 위해서다. <see cref="HttpClient"/>는 스레드 안전하므로 모든 봇이 <see cref="LoginApiClient"/> 하나를 공유한다.
/// </remarks>
public sealed class ScenarioRunner(LoginApiClient loginApi, TimeProvider timeProvider, TextWriter output)
{
    /// <returns>모든 단계가 성공했으면 true.</returns>
    public async Task<bool> RunAsync(IScenario scenario, int count, int concurrency, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(concurrency, 1);

        await output.WriteLineAsync($"시나리오 '{scenario.Name}' 실행: 봇 {count}개, 동시 실행 {concurrency}개");

        var recorder = new ScenarioRecorder();
        var credentials = new InMemoryGuestCredentialStore();
        using var gate = new SemaphoreSlim(concurrency);

        var bots = Enumerable.Range(1, count).Select(async index =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                var session = new ClientSession(loginApi, credentials, $"bot-{index}", timeProvider);
                await scenario.RunAsync(session, recorder, cancellationToken);
            }
            finally
            {
                gate.Release();
            }
        });
        try
        {
            await Task.WhenAll(bots);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // 긴 부하 테스트를 중간에 멈춰도 그때까지 끝난 단계의 측정값은 보여 준다. 취소 자체는 호출자에게 그대로 알린다.
            await output.WriteLineAsync("취소됨: 지금까지 끝난 단계만 집계합니다.");
            await WriteSummaryAsync(recorder.Records);
            throw;
        }

        await WriteSummaryAsync(recorder.Records);
        return recorder.Records.All(r => r.Succeeded);
    }

    private async Task WriteSummaryAsync(IReadOnlyCollection<StepRecord> records)
    {
        if (records.Count == 0)
        {
            await output.WriteLineAsync("기록된 단계가 없습니다.");
            return;
        }

        // 단계는 처음 기록된 순서대로 보여 준다(시나리오 흐름 순서와 같다).
        foreach (var step in records.GroupBy(r => r.Step))
        {
            var latencies = step.Select(r => r.Elapsed.TotalMilliseconds).Order().ToArray();
            var succeeded = step.Count(r => r.Succeeded);
            await output.WriteLineAsync(string.Create(
                CultureInfo.InvariantCulture,
                $"  {step.Key}: 성공 {succeeded}/{latencies.Length}, 평균 {latencies.Average():F1}ms, "
                + $"p50 {Percentile(latencies, 0.50):F1}ms, p95 {Percentile(latencies, 0.95):F1}ms, 최대 {latencies[^1]:F1}ms"));

            foreach (var failure in step.Where(r => !r.Succeeded).GroupBy(r => r.FailureReason))
            {
                await output.WriteLineAsync($"    실패 {failure.Count()}건: {failure.Key}");
            }
        }
    }

    // 최근접 순위(nearest-rank) 방식. 표본이 적은 더미 테스트에서는 보간 없이 실제 측정값 중 하나를 보여 주는 편이 읽기 쉽다.
    private static double Percentile(double[] sorted, double percentile)
    {
        var rank = (int)Math.Ceiling(percentile * sorted.Length);
        return sorted[Math.Clamp(rank - 1, 0, sorted.Length - 1)];
    }
}
