namespace MyGame.LoginServer.Options;

/// <summary>로그인 엔드포인트의 IP별 고정 윈도 레이트 리밋 (AGENTS.md §4.2, §7.2).</summary>
public sealed class LoginRateLimitOptions
{
    public const string SectionName = "RateLimiting:Login";

    /// <summary>윈도 하나에서 허용하는 요청 수.</summary>
    public int PermitLimit { get; init; }

    /// <summary>윈도 길이(초).</summary>
    public int WindowSeconds { get; init; }
}
