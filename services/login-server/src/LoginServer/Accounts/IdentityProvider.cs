namespace MyGame.LoginServer.Accounts;

/// <summary>account_identities.provider 값. DB의 CHECK 제약·COMMENT와 번호를 맞춘다 (V0001).</summary>
public enum IdentityProvider : short
{
    Password = 1,
    Guest = 2,
}
