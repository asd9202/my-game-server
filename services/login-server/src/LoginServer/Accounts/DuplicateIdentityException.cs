namespace MyGame.LoginServer.Accounts;

/// <summary>
/// 만들려는 로그인 수단(provider, provider_subject)이 이미 있어 계정 생성이 거부됐다(PK 위반).
/// 같은 아이디로 동시에 두 요청이 들어와 한쪽이 먼저 만든 경우에 생긴다.
/// </summary>
public sealed class DuplicateIdentityException(Exception innerException)
    : Exception("로그인 수단이 이미 존재합니다.", innerException);
