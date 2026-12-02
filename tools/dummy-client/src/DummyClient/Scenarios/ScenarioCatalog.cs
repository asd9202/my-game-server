namespace MyGame.DummyClient.Scenarios;

/// <summary>이름으로 실행할 수 있는 시나리오 목록. 새 시나리오는 여기에 추가한다.</summary>
public static class ScenarioCatalog
{
    public static IReadOnlyList<IScenario> All { get; } =
    [
        new GuestLoginScenario(),
    ];

    public static IScenario? Find(string name) =>
        All.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
}
