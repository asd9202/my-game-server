namespace MyGame.DummyClient.Session;

/// <summary>아이디/비밀번호 로그인 동작 선택. 동의 값은 아이디에 연결된 계정이 없어 새로 만들 때만 서버가 사용한다.</summary>
/// <param name="AgreeTerms">신규 생성 시 필수 약관 동의. false면 서버가 TERMS_NOT_AGREED로 거절하는지 확인할 수 있다.</param>
/// <param name="AgreeMarketing">신규 생성 시 마케팅 수신 동의.</param>
public sealed record PasswordLoginOptions(bool AgreeTerms = true, bool AgreeMarketing = false);
