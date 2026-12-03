namespace MyGame.LoginServer.Security;

/// <summary>
/// 비싼 동기 계산(Argon2id)의 동시 실행 수와 대기 시간을 제한한다. <see cref="Argon2PasswordHasher"/>에서 분리해
/// 실제 해시 없이 "차례를 못 얻으면 거절"을 결정적으로 테스트할 수 있게 한다.
/// </summary>
public sealed class HashingSlots(int maxConcurrency, TimeSpan maxQueueWait) : IDisposable
{
    // 기다리는 요청은 WaitAsync로 스레드를 놓아 두므로, 대기열이 길어져도 스레드 풀은 고갈되지 않는다.
    private readonly SemaphoreSlim _slots = new(maxConcurrency, maxConcurrency);

    /// <exception cref="PasswordHasherBusyException"><paramref name="maxQueueWait"/> 안에 차례를 얻지 못했다.</exception>
    public async Task<T> RunAsync<T>(Func<T> compute, CancellationToken cancellationToken)
    {
        if (!await _slots.WaitAsync(maxQueueWait, cancellationToken))
        {
            throw new PasswordHasherBusyException();
        }

        try
        {
            // 차례를 얻은 뒤의 계산은 동기로 한다. Task.Run으로 넘겨도 같은 스레드 풀에서 돌 뿐 이득이 없다.
            return compute();
        }
        finally
        {
            _slots.Release();
        }
    }

    public void Dispose() => _slots.Dispose();
}
