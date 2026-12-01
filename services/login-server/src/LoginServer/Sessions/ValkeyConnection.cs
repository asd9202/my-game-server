using Microsoft.Extensions.Options;
using MyGame.LoginServer.Options;
using StackExchange.Redis;

namespace MyGame.LoginServer.Sessions;

/// <summary>
/// 앱 전체가 공유하는 Valkey 연결. ConnectionMultiplexer는 내부에서 명령을 다중화하므로 요청마다 만들지 않는다.
/// 처음 필요할 때 비동기로 연결한다. DI 팩토리에서 동기 <c>Connect</c>를 부르면 첫 요청의 스레드가
/// 연결이 끝날 때까지(Valkey가 내려가 있으면 connectTimeout만큼) 막히기 때문이다.
/// </summary>
public sealed class ValkeyConnection(IOptions<ConnectionStringsOptions> options) : IAsyncDisposable
{
    private readonly Lazy<Task<IConnectionMultiplexer>> _connection = new(() => ConnectAsync(options.Value.Valkey));

    public Task<IConnectionMultiplexer> GetAsync() => _connection.Value;

    public async ValueTask DisposeAsync()
    {
        if (_connection.IsValueCreated)
        {
            await (await _connection.Value).DisposeAsync();
        }
    }

    private static async Task<IConnectionMultiplexer> ConnectAsync(string connectionString)
    {
        var configuration = ConfigurationOptions.Parse(connectionString);
        // Valkey가 잠시 내려가 있어도 예외 대신 백그라운드에서 재연결을 시도한다. 그동안의 명령은 실패한다.
        configuration.AbortOnConnectFail = false;
        return await ConnectionMultiplexer.ConnectAsync(configuration);
    }
}
