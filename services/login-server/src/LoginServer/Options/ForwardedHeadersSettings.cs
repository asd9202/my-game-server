namespace MyGame.LoginServer.Options;

/// <summary>
/// 리버스 프록시·로드밸런서 뒤에서 실제 클라이언트 IP를 X-Forwarded-For 헤더로 복원하는 설정.
/// 복원하지 않으면 모든 요청의 RemoteIpAddress가 프록시 주소가 되어, IP별 레이트 리밋이 서비스 전체 한도로 바뀐다.
/// </summary>
public sealed class ForwardedHeadersSettings
{
    public const string SectionName = "ForwardedHeaders";

    /// <summary>프록시 없이 직접 받는 환경(로컬)은 false. 켜면 <see cref="KnownNetworks"/>가 하나 이상 있어야 한다.</summary>
    public bool Enabled { get; init; }

    /// <summary>
    /// X-Forwarded-For를 믿어도 되는 프록시의 네트워크(CIDR, 예: <c>10.0.0.0/8</c>).
    /// 아무 곳에서 온 헤더를 믿으면 클라이언트가 IP를 위조해 레이트 리밋을 우회할 수 있으므로 반드시 지정한다.
    /// 실제 사내망 주소이므로 설정 파일이 아닌 환경 변수(<c>ForwardedHeaders__KnownNetworks__0</c> …)로 주입한다 (AGENTS.md §7.1).
    /// </summary>
    public string[] KnownNetworks { get; init; } = [];

    /// <summary>
    /// X-Forwarded-For를 오른쪽(앱에 가까운 쪽)부터 몇 개까지 처리할지. 앱 앞에 놓인 신뢰 프록시 단 수와 맞춘다.
    /// 예: 클라이언트 → CDN → 내부 LB → 앱이면 2. 기본값 1(프록시 한 단). 단 수보다 작으면 중간 프록시 IP가
    /// 클라이언트 IP로 잡혀 그 프록시를 거친 사용자들이 레이트 리밋을 함께 쓰게 된다.
    /// 처리 중에 KnownNetworks 밖의 주소를 만나면 거기서 멈추므로, 중간 프록시 네트워크도 모두 KnownNetworks에 넣어야 한다.
    /// </summary>
    public int ForwardLimit { get; init; } = 1;
}
