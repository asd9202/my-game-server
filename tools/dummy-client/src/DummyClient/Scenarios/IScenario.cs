using MyGame.DummyClient.Session;

namespace MyGame.DummyClient.Scenarios;

/// <summary>
/// 봇 한 명이 수행하는 정해진 흐름. 러너가 봇마다 새 <see cref="ClientSession"/>을 만들어 여러 번 동시에 실행한다.
/// </summary>
/// <remarks>새 시나리오는 이 인터페이스를 구현하고 <see cref="ScenarioCatalog"/>에 등록한다.</remarks>
public interface IScenario
{
    string Name { get; }

    string Description { get; }

    /// <summary>
    /// 흐름을 실행한다. 각 단계는 <see cref="ScenarioRecorder.MeasureAsync"/>로 감싸 결과·소요 시간을 남긴다.
    /// 한 단계가 실패하면 이후 단계는 의미가 없으므로 바로 끝낸다.
    /// </summary>
    Task RunAsync(ClientSession session, ScenarioRecorder recorder, CancellationToken cancellationToken);
}
