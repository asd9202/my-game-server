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
}
