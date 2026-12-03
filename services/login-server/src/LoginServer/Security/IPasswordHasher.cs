namespace MyGame.LoginServer.Security;

/// <summary>
/// 사람이 정한 비밀번호의 해시·검증. 로그인 로직이 실제 Argon2id 비용 없이 단위 테스트되고,
/// "잠금 중에는 검증하지 않는다" 같은 호출 여부를 확인할 수 있도록 인터페이스로 분리한다.
/// 비동기인 이유: 구현이 동시 실행 수를 제한하며, 차례를 기다리는 동안 스레드를 붙잡지 않아야 한다.
/// </summary>
public interface IPasswordHasher
{
    /// <summary>salt와 파라미터가 들어 있는 인코딩 문자열을 돌려준다. 그대로 credential_hash에 저장한다.</summary>
    /// <exception cref="PasswordHasherBusyException">차례를 기다리는 시간이 상한을 넘었다.</exception>
    Task<string> HashAsync(string password, CancellationToken cancellationToken);

    /// <exception cref="PasswordHasherBusyException">차례를 기다리는 시간이 상한을 넘었다.</exception>
    Task<bool> VerifyAsync(string password, string encodedHash, CancellationToken cancellationToken);

    /// <summary>
    /// 어떤 비밀번호와도 맞지 않지만 실제 해시와 같은 비용으로 검증되는 해시. 검증할 해시가 없는 경로(탈퇴 계정)에서
    /// 응답 시간을 실제 검증과 맞추는 데 쓴다.
    /// </summary>
    string DecoyHash { get; }
}
