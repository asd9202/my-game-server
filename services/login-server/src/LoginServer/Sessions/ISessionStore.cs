namespace MyGame.LoginServer.Sessions;

/// <summary>세션 토큰 저장소. 게이트웨이가 같은 키로 토큰을 검증한다(AGENTS.md §1.3).</summary>
public interface ISessionStore
{
    /// <summary>토큰 → account_id 매핑을 TTL과 함께 저장한다.</summary>
    Task CreateAsync(string token, long accountId, TimeSpan ttl, CancellationToken cancellationToken);

    /// <summary>토큰에 연결된 account_id. 없거나 만료됐으면 null.</summary>
    Task<long?> FindAccountIdAsync(string token, CancellationToken cancellationToken);
}
