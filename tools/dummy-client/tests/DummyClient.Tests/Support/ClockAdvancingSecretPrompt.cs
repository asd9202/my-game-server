using MyGame.DummyClient.Interactive;

namespace MyGame.DummyClient.Tests.Support;

/// <summary>입력을 받는 동안 시간이 흐른 것처럼, 비밀값을 읽은 뒤 시계를 <paramref name="advanceTo"/>로 옮긴다.</summary>
public sealed class ClockAdvancingSecretPrompt(ISecretPrompt inner, ManualTimeProvider clock, DateTimeOffset advanceTo) : ISecretPrompt
{
    public async Task<string?> ReadSecretAsync(string prompt, CancellationToken cancellationToken)
    {
        var secret = await inner.ReadSecretAsync(prompt, cancellationToken);
        clock.Now = advanceTo;
        return secret;
    }
}
