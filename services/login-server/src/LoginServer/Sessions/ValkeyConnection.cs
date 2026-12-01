using Microsoft.Extensions.Options;
using MyGame.LoginServer.Options;
using StackExchange.Redis;

namespace MyGame.LoginServer.Sessions;

/// <summary>
/// 앱 전체가 공유하는 Valkey 연결. ConnectionMultiplexer는 내부에서 명령을 다중화하므로 요청마다 만들지 않는다.
/// 처음 필요할 때 비동기로 연결한다. DI 팩토리에서 동기 <c>Connect</c>를 부르면 첫 요청의 스레드가
/// 연결이 끝날 때까지(Valkey가 내려가 있으면 connectTimeout만큼) 막히기 때문이다.
/// </summary>
public sealed class ValkeyConnection(IOptions<ConnectionStringsOptions> options) : IDisposable, IAsyncDisposable
{
    private readonly Lazy<Task<IConnectionMultiplexer>> _connection = new(() => ConnectAsync(options.Value.Valkey));

    public Task<IConnectionMultiplexer> GetAsync() => _connection.Value;

    // DI 컨테이너는 상황에 따라 동기(Dispose) 또는 비동기(DisposeAsync)로 정리한다.
    // IAsyncDisposable만 구현하면 동기 정리 시 InvalidOperationException이 나므로 둘 다 구현한다.
    public void Dispose() => TryGetConnected()?.Dispose();

    public async ValueTask DisposeAsync()
    {
        if (TryGetConnected() is { } connection)
        {
            await connection.DisposeAsync();
        }
    }

    // 연결에 성공한 멀티플렉서만 정리한다. 아직 연결 전이거나 연결 작업이 실패했다면 정리할 것이 없고,
    // 실패한 작업을 기다리면 종료 중에 그 예외가 다시 던져진다.
    private IConnectionMultiplexer? TryGetConnected() =>
        _connection.IsValueCreated && _connection.Value.IsCompletedSuccessfully ? _connection.Value.Result : null;

    private static async Task<IConnectionMultiplexer> ConnectAsync(string connectionString)
    {
        var configuration = ConfigurationOptions.Parse(connectionString);
        // Valkey가 잠시 내려가 있어도 예외 대신 백그라운드에서 재연결을 시도한다. 그동안의 명령은 실패한다.
        configuration.AbortOnConnectFail = false;
        return await ConnectionMultiplexer.ConnectAsync(configuration);
    }
}
