namespace MyGame.LoginServer.Accounts;

/// <summary>게스트 로그인 수단과 그 계정의 상태. 로그인 판정에 필요한 값만 담는다.</summary>
public sealed record GuestIdentity(
    long AccountId,
    string CredentialHash,
    AccountStatus Status,
    DateTimeOffset? SuspendedUntil,
    DateTimeOffset? DeletedAt);
