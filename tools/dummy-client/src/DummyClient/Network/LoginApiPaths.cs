namespace MyGame.DummyClient.Network;

/// <summary>
/// 로그인 서버 엔드포인트 경로. 로그인 수단마다 엔드포인트가 따로 있다(ADR 0003).
/// 앞에 '/'를 붙이지 않아 HttpClient.BaseAddress의 경로 뒤에 이어 붙는다.
/// </summary>
public static class LoginApiPaths
{
    public const string GuestLogin = "v1/auth/guest";
    public const string PasswordLogin = "v1/auth/password";
    public const string LinkPassword = "v1/auth/link/password";
}
