namespace MyGame.DummyClient.Session;

/// <summary>게스트 로그인 동작 선택.</summary>
/// <param name="CreateNew">저장된 게스트가 있어도 무시하고 새 게스트 계정을 만든다. 성공하면 저장된 값을 덮어쓴다.</param>
/// <param name="AgreeTerms">신규 생성 시 필수 약관 동의. false면 서버가 TERMS_NOT_AGREED로 거절하는지 확인할 수 있다.</param>
/// <param name="AgreeMarketing">신규 생성 시 마케팅 수신 동의.</param>
public sealed record GuestLoginOptions(bool CreateNew = false, bool AgreeTerms = true, bool AgreeMarketing = false);
