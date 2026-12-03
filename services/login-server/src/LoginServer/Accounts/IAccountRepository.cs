namespace MyGame.LoginServer.Accounts;

/// <summary>
/// 계정 저장소. 로그인 로직(<see cref="Auth.GuestLoginService"/>, <see cref="Auth.PasswordLoginService"/>)이
/// DB 없이 단위 테스트되도록 인터페이스로 분리한다. 로그인 수단은 (provider, subject)로 식별한다.
/// </summary>
public interface IAccountRepository
{
    /// <summary>
    /// 계정과 로그인 수단을 함께 만들고 새 account_id를 돌려준다.
    /// 같은 로그인 수단이 이미 있으면 아무것도 만들지 않고 <see cref="DuplicateIdentityException"/>을 던진다.
    /// </summary>
    Task<long> CreateAccountWithIdentityAsync(
        IdentityProvider provider,
        string subject,
        string credentialHash,
        DateTimeOffset now,
        bool marketingAgreed,
        CancellationToken cancellationToken);

    /// <summary>
    /// 방금 만든 계정을 지운다(로그인 수단은 FK CASCADE로 함께 지워진다).
    /// 계정 생성 직후 세션 발급에 실패해, 아무에게도 로그인 결과를 전달하지 못한 계정을 되돌리는 보상 처리 전용이다.
    /// </summary>
    Task DeleteUnusedAccountAsync(long accountId, CancellationToken cancellationToken);

    /// <summary>로그인 수단을 찾는다. 없으면 null.</summary>
    Task<AccountIdentity?> FindIdentityAsync(IdentityProvider provider, string subject, CancellationToken cancellationToken);

    /// <summary>
    /// 로그인 성공 시각을 계정(last_login_at)과 로그인 수단(last_used_at)에 기록하고,
    /// 로그인 수단의 연속 실패 횟수·잠금을 초기화한다.
    /// </summary>
    Task RecordLoginAsync(
        long accountId, IdentityProvider provider, string subject, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// 로그인 수단의 연속 실패 횟수를 하나 올린다. <paramref name="maxFailedAttempts"/>에 도달하면
    /// <paramref name="lockedUntil"/>까지 잠그고 횟수를 0으로 되돌린다. 이번 실패로 잠겼으면 true.
    /// <paramref name="now"/> 기준으로 이미 잠겨 있으면 아무것도 바꾸지 않는다(동시 요청이 잠금을 연장하지 못하게).
    /// </summary>
    Task<bool> RecordFailedLoginAsync(
        IdentityProvider provider,
        string subject,
        int maxFailedAttempts,
        DateTimeOffset now,
        DateTimeOffset lockedUntil,
        CancellationToken cancellationToken);

    /// <summary>
    /// 연동하기 전에 결과를 미리 판정한다. 연동할 수 있으면 <see cref="LinkIdentityResult.Linked"/>(아무것도 쓰지 않음),
    /// 아니면 <see cref="LinkIdentityAsync"/>가 돌려줄 것과 같은 거절 사유. 비싼 해시 계산 전에 거절할 요청을 걸러 내는 용도이며,
    /// 이 조회와 실제 연동 사이에 상태가 바뀔 수 있으므로 최종 판정은 <see cref="LinkIdentityAsync"/>가 한다.
    /// </summary>
    Task<LinkIdentityResult> CheckLinkAsync(
        long accountId, IdentityProvider provider, string subject, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// 기존 계정에 로그인 수단을 추가한다(연동). 충돌은 DB 제약 위반으로 판정한다(ADR 0003).
    /// 계정이 탈퇴했거나 로그인할 수 없는 상태(정지 중·차단)면 <see cref="LinkIdentityResult.AccountNotFound"/>.
    /// </summary>
    Task<LinkIdentityResult> LinkIdentityAsync(
        long accountId,
        IdentityProvider provider,
        string subject,
        string credentialHash,
        DateTimeOffset now,
        CancellationToken cancellationToken);
}
