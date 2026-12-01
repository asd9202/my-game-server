namespace MyGame.LoginServer.Accounts;

/// <summary>accounts.status 값. DB의 CHECK 제약·COMMENT와 번호를 맞춘다 (V0001).</summary>
public enum AccountStatus : short
{
    Active = 1,
    Suspended = 2,
    Banned = 3,
}
