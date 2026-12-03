using MyGame.LoginServer.Security;

namespace MyGame.LoginServer.Tests.Auth;

/// <summary>해시 동시 실행 제한. 계산을 직접 붙잡아 두어 "차례를 못 얻는" 상황을 타이밍에 기대지 않고 만든다.</summary>
public sealed class HashingSlotsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AllSlotsBusyBeyondMaxWait_ThrowsBusy_ThenWorksAfterRelease()
    {
        using var slots = new HashingSlots(maxConcurrency: 1, maxQueueWait: TimeSpan.FromMilliseconds(50));
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();

        // 유일한 슬롯을 차지한 채 멈춰 있는 계산.
        var holder = Task.Run(
            () => slots.RunAsync(
                () =>
                {
                    started.Set();
                    release.Wait(Ct);
                    return 1;
                },
                Ct),
            Ct);
        started.Wait(Ct);

        await Assert.ThrowsAsync<PasswordHasherBusyException>(() => slots.RunAsync(() => 2, Ct));

        release.Set();
        Assert.Equal(1, await holder);
        // 슬롯이 반환됐으므로 다음 호출은 바로 실행된다.
        Assert.Equal(3, await slots.RunAsync(() => 3, Ct));
    }

    [Fact]
    public async Task ComputeThrows_SlotIsStillReleased()
    {
        using var slots = new HashingSlots(maxConcurrency: 1, maxQueueWait: TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAsync<InvalidOperationException>(() => slots.RunAsync<int>(() => throw new InvalidOperationException(), Ct));

        Assert.Equal(1, await slots.RunAsync(() => 1, Ct));
    }
}
