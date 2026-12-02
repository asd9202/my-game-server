namespace MyGame.DummyClient.Tests.Support;

/// <summary>항상 같은 시각을 돌려주는 <see cref="TimeProvider"/>. 세션 만료 판정을 고정된 시각으로 검증한다.</summary>
public sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
