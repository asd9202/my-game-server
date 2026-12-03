using StackExchange.Redis;

namespace MyGame.LoginServer.Sessions;

public sealed class ValkeySessionStore(ValkeyConnection valkey) : ISessionStore
{
    public async Task CreateAsync(string token, long accountId, TimeSpan ttl, CancellationToken cancellationToken)
    {
        // StackExchange.Redis 명령은 CancellationToken을 받지 않으므로 기다리는 쪽에서만 취소를 반영한다.
        var connection = await valkey.GetAsync().WaitAsync(cancellationToken);
        // NX(When.NotExists): 256비트 난수 토큰이 겹칠 일은 사실상 없지만, 겹치면 남의 세션을 덮어쓰지 않고 실패시킨다.
        var created = await connection.GetDatabase()
            .StringSetAsync(SessionKeys.For(token), accountId, ttl, When.NotExists)
            .WaitAsync(cancellationToken);

        if (!created)
        {
            throw new InvalidOperationException("세션 토큰이 이미 존재합니다.");
        }
    }

    public async Task<long?> FindAccountIdAsync(string token, CancellationToken cancellationToken)
    {
        var connection = await valkey.GetAsync().WaitAsync(cancellationToken);
        var value = await connection.GetDatabase().StringGetAsync(SessionKeys.For(token)).WaitAsync(cancellationToken);
        // 만료된 키는 Valkey가 지우므로 값이 없다. 숫자가 아닌 값은 이 서비스가 쓴 키가 아니므로 무효로 본다.
        return value.HasValue && long.TryParse(value.ToString(), out var accountId) ? accountId : null;
    }
}
