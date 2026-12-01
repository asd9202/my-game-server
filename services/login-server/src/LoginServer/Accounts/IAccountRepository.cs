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

    /// <summary>
    /// 방금 만든 계정을 지운다(로그인 수단은 FK CASCADE로 함께 지워진다).
    /// 계정 생성 직후 세션 발급에 실패해, 비밀값을 아무에게도 전달하지 못한 계정을 되돌리는 보상 처리 전용이다.
    /// </summary>
    Task DeleteUnusedAccountAsync(long accountId, CancellationToken cancellationToken);

    /// <summary>게스트 ID로 로그인 수단을 찾는다. 없으면 null.</summary>
    Task<GuestIdentity?> FindGuestAsync(string guestId, CancellationToken cancellationToken);

    /// <summary>로그인 성공 시각을 계정(last_login_at)과 로그인 수단(last_used_at)에 기록한다.</summary>
    Task RecordGuestLoginAsync(long accountId, string guestId, DateTimeOffset now, CancellationToken cancellationToken);
}
