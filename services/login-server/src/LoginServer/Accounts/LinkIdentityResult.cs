namespace MyGame.LoginServer.Accounts;

/// <summary>로그인 수단 연동 결과 (ADR 0003 연동 충돌 규칙).</summary>
public enum LinkIdentityResult
{
    Linked,

    /// <summary>같은 로그인 수단(provider, provider_subject)이 이미 다른 계정에 연결되어 있다.</summary>
    SubjectTaken,

    /// <summary>이 계정에 같은 종류(provider)의 로그인 수단이 이미 있다.</summary>
    ProviderAlreadyLinked,

    /// <summary>계정이 없거나, 탈퇴했거나, 로그인할 수 없는 상태(정지 중·차단)다. 세션만 남아 있는 경우.</summary>
    AccountNotFound,
}
