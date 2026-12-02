namespace MyGame.DummyClient.Session;

/// <summary>
/// 서버가 게스트 계정을 만들었지만 자격 증명을 저장하지 못했다. 서버는 비밀값을 다시 주지 않으므로
/// 이 게스트로는 이번 실행이 끝나면 다시 로그인할 수 없다. 사용자에게 이 사실을 분명히 알리기 위해 일반 I/O 오류와 구분한다.
/// </summary>
/// <remarks>메시지에는 게스트 ID만 넣고 비밀값은 넣지 않는다(AGENTS.md §4.3).</remarks>
public sealed class GuestCredentialSaveException(string guestId, Exception innerException)
    : Exception($"게스트 계정({guestId})은 만들어졌지만 자격 증명을 저장하지 못했습니다: {innerException.Message}", innerException)
{
    public string GuestId { get; } = guestId;
}
