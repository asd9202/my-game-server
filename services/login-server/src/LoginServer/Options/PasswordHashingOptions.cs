namespace MyGame.LoginServer.Options;

/// <summary>비밀번호 해시(Argon2id) 실행 제한 (ADR 0005).</summary>
public sealed class PasswordHashingOptions
{
    public const string SectionName = "PasswordHashing";

    /// <summary>
    /// 동시에 계산하는 해시·검증의 최대 개수. 해시 하나가 CPU 코어 하나와 약 19MiB를 수십 ms 동안 쓰므로,
    /// 이 값이 해시에 쓰는 CPU·메모리의 상한이 된다. 넘는 요청은 차례를 기다린다.
    /// </summary>
    public int MaxConcurrency { get; init; }

    /// <summary>
    /// 차례를 기다리는 최대 시간(ms). 넘으면 기다리지 않고 429(RATE_LIMITED)로 거절한다.
    /// 요청이 몰릴 때 대기열이 끝없이 길어져 정상 사용자가 클라이언트 타임아웃까지 묶이는 것을 막는다.
    /// </summary>
    public int MaxQueueWaitMilliseconds { get; init; }
}
