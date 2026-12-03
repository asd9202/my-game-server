namespace MyGame.LoginServer.Accounts;

/// <summary>로그인 수단(account_identities 행)과 그 계정의 상태. 로그인 판정에 필요한 값만 담는다.</summary>
public sealed record AccountIdentity(
    long AccountId,
    string CredentialHash,
    int FailedLoginCount,
    DateTimeOffset? LockedUntil,
    AccountStatus Status,
    DateTimeOffset? SuspendedUntil,
    DateTimeOffset? DeletedAt);
