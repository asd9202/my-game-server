using System.Diagnostics.CodeAnalysis;
using MyGame.DummyClient.Network;

namespace MyGame.DummyClient.Session;

/// <summary>로그인 시도 결과. 모든 로그인 수단이 같은 모양으로 돌려준다.</summary>
public sealed class LoginOutcome
{
    private LoginOutcome(AuthSession? session, LoginApiFailure? failure, bool isNewAccount)
    {
        Session = session;
        Failure = failure;
        IsNewAccount = isNewAccount;
    }

    public AuthSession? Session { get; }

    public LoginApiFailure? Failure { get; }

    /// <summary>이번 요청으로 계정이 새로 만들어졌는지(게스트 최초 로그인, 소셜 신규 유저).</summary>
    public bool IsNewAccount { get; }

    [MemberNotNullWhen(true, nameof(Session))]
    [MemberNotNullWhen(false, nameof(Failure))]
    public bool IsSuccess => Session is not null;

    public static LoginOutcome Succeeded(AuthSession session, bool isNewAccount) => new(session, null, isNewAccount);

    public static LoginOutcome Failed(LoginApiFailure failure) => new(null, failure, false);
}
