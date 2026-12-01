namespace MyGame.LoginServer.Options;

/// <summary>
/// 데이터 저장소 연결 문자열. 비밀번호가 들어가므로 설정 파일에 두지 않고
/// 환경 변수(<c>ConnectionStrings__Postgres</c>, <c>ConnectionStrings__Valkey</c>)로만 주입한다 (AGENTS.md §7.1).
/// </summary>
public sealed class ConnectionStringsOptions
{
    public const string SectionName = "ConnectionStrings";

    /// <summary>Npgsql 연결 문자열 (예: <c>Host=...;Username=...;Password=...;Database=...</c>).</summary>
    public string Postgres { get; init; } = string.Empty;

    /// <summary>StackExchange.Redis 설정 문자열 (예: <c>host:port,password=...</c>).</summary>
    public string Valkey { get; init; } = string.Empty;
}
