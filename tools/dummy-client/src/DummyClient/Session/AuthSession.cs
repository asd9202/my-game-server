namespace MyGame.DummyClient.Session;

/// <summary>어떤 수단으로 로그인했는지. 새 로그인 수단을 붙일 때 값을 추가한다.</summary>
public enum LoginMethod
{
    Guest,
    Password,
}

/// <summary>
/// 로그인에 성공해 받은 세션. 서버는 수단 검증 뒤의 단계(세션 발급, 게이트웨이 주소)를 모든 수단이 공유하므로(ADR 0003)
/// 클라이언트 쪽 세션 모양도 수단과 무관하게 같다. 게이트웨이 접속 기능은 이 값을 사용한다.
/// </summary>
public sealed record AuthSession(LoginMethod Method, string SessionToken, DateTimeOffset ExpiresAt, string GatewayEndpoint)
{
    // record가 자동으로 만드는 ToString은 모든 속성을 출력한다. 세션 토큰이 콘솔·로그에 새지 않도록 뺀다(AGENTS.md §4.3).
    public override string ToString() =>
        $"{nameof(AuthSession)} {{ Method = {Method}, ExpiresAt = {ExpiresAt:O}, GatewayEndpoint = {GatewayEndpoint} }}";
}
