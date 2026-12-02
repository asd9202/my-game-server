namespace MyGame.DummyClient.Session;

/// <summary>
/// 게스트 재로그인에 필요한 값. 서버는 guest_secret의 해시만 보관하고 원문은 계정 생성 응답에서 한 번만 주므로(ADR 0003)
/// 클라이언트가 보관해야 한다.
/// </summary>
public sealed record GuestCredential(string GuestId, string GuestSecret)
{
    // 자동 생성 ToString은 GuestSecret까지 출력하므로 식별자만 남긴다(AGENTS.md §4.3).
    public override string ToString() => $"{nameof(GuestCredential)} {{ GuestId = {GuestId} }}";
}
