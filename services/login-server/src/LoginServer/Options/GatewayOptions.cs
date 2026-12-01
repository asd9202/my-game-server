namespace MyGame.LoginServer.Options;

public sealed class GatewayOptions
{
    public const string SectionName = "Gateway";

    /// <summary>
    /// 로그인 응답으로 클라이언트에 알려줄 게이트웨이 주소(host:port).
    /// 실제 호스트는 저장소에 두지 않으므로 dev/prod에서는 환경 변수 <c>Gateway__PublicEndpoint</c>로 주입한다 (AGENTS.md §7.1).
    /// </summary>
    public string PublicEndpoint { get; init; } = string.Empty;
}
