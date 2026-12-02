using System.Collections.Concurrent;
using System.Diagnostics;
using Google.Protobuf;
using MyGame.DummyClient.Session;

namespace MyGame.DummyClient.Scenarios;

/// <summary>단계 하나의 실행 기록. 실패면 <see cref="FailureReason"/>에 원인이 들어간다.</summary>
public sealed record StepRecord(string Step, TimeSpan Elapsed, string? FailureReason)
{
    public bool Succeeded => FailureReason is null;
}

/// <summary>
/// 여러 봇이 동시에 남기는 단계별 결과와 소요 시간을 모은다. 스레드 안전하다.
/// </summary>
public sealed class ScenarioRecorder
{
    private readonly ConcurrentQueue<StepRecord> _records = new();

    public IReadOnlyCollection<StepRecord> Records => _records;

    /// <summary>
    /// 로그인 단계를 실행하고 기록한다. 통신 오류도 실패로 기록하고 예외 대신 null을 돌려주어,
    /// 봇 하나의 오류가 다른 봇이나 전체 실행을 멈추지 않게 한다. 사용자가 취소한 경우만 그대로 던진다.
    /// </summary>
    public async Task<LoginOutcome?> MeasureAsync(string step, Func<Task<LoginOutcome>> action, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            var outcome = await action();
            Record(step, started, outcome.IsSuccess ? null : outcome.Failure.ToString());
            return outcome;
        }
        catch (HttpRequestException ex)
        {
            Record(step, started, $"연결 실패: {ex.HttpRequestError}");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Record(step, started, "타임아웃");
        }
        catch (InvalidProtocolBufferException)
        {
            Record(step, started, "응답 해석 실패");
        }

        return null;
    }

    private void Record(string step, long started, string? failureReason) =>
        _records.Enqueue(new StepRecord(step, Stopwatch.GetElapsedTime(started), failureReason));
}
