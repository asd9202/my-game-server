namespace MyGame.LoginServer.Accounts;

/// <summary>
/// 계정 저장소. 로그인 로직(<see cref="Auth.GuestLoginService"/>)이 DB 없이 단위 테스트되도록 인터페이스로 분리한다.
/// </summary>
public interface IAccountRepository
{
    /// <summary>계정과 게스트 로그인 수단을 함께 만들고 새 account_id를 돌려준다.</summary>
    Task<long> CreateGuestAccountAsync(
        string guestId,
        string credentialHash,
        DateTimeOffset now,
        bool marketingAgreed,
        CancellationToken cancellationToken);

    /// <summary>게스트 ID로 로그인 수단을 찾는다. 없으면 null.</summary>
    Task<GuestIdentity?> FindGuestAsync(string guestId, CancellationToken cancellationToken);

    /// <summary>로그인 성공 시각을 계정(last_login_at)과 로그인 수단(last_used_at)에 기록한다.</summary>
    Task RecordGuestLoginAsync(long accountId, string guestId, DateTimeOffset now, CancellationToken cancellationToken);
}
