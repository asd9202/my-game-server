namespace MyGame.LoginServer.Auth;

/// <summary>발급한 세션. 수단별 응답 메시지(GuestLoginResponse 등)의 공통 필드로 옮겨 담는다.</summary>
public sealed record IssuedSession(string Token, long ExpiresAtUnixMs, string GatewayEndpoint);
