namespace MyGame.DummyClient.Network;

/// <summary>
/// 로그인 서버가 받는 HTTP 바디 형식. 서버 코드에도 같은 상수가 있지만 서비스 소스를 직접 참조하지 않으므로(AGENTS.md §2)
/// 클라이언트 쪽에 따로 둔다.
/// </summary>
public static class ProtobufMediaType
{
    public const string Value = "application/x-protobuf";
}
