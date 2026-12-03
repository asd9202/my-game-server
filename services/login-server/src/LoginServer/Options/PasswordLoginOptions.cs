namespace MyGame.LoginServer.Options;

/// <summary>아이디/비밀번호 로그인의 연속 실패 잠금 (ADR 0005). 로그인 수단별로 센다.</summary>
public sealed class PasswordLoginOptions
{
    public const string SectionName = "PasswordLogin";

    /// <summary>이 횟수만큼 연속으로 틀리면 잠근다.</summary>
    public int MaxFailedAttempts { get; init; }

    /// <summary>잠금 시간(초).</summary>
    public int LockoutSeconds { get; init; }
}
