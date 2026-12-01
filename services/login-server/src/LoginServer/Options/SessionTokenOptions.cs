namespace MyGame.LoginServer.Options;

public sealed class SessionTokenOptions
{
    public const string SectionName = "Session";

    /// <summary>세션 토큰 유효 시간(초). Valkey 키 TTL로 쓰인다. 0 이하이면 시작 시점에 실패한다.</summary>
    public int TtlSeconds { get; init; }
}
