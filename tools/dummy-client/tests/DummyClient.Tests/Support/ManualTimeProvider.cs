namespace MyGame.DummyClient.Tests.Support;

/// <summary>테스트가 직접 시각을 옮길 수 있는 <see cref="TimeProvider"/>. 명령 실행 도중 세션이 만료되는 상황을 만든다.</summary>
public sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}
