namespace MyGame.LoginServer.Sessions;

/// <summary>
/// 세션 관련 Valkey 키 형식 (AGENTS.md §5.2 <c>&lt;서비스&gt;:&lt;도메인&gt;:&lt;식별자&gt;</c>).
/// 게이트웨이와 공유하는 계약이므로 바꾸려면 영향 범위를 확인해야 한다(AGENTS.md §10).
/// </summary>
public static class SessionKeys
{
    public static string For(string token) => $"login:session:{token}";
}
