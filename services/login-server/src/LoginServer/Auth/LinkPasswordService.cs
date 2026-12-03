using MyGame.LoginServer.Accounts;
using MyGame.LoginServer.Security;
using MyGame.Protocol.Common.V1;
using MyGame.Protocol.Login.V1;

namespace MyGame.LoginServer.Auth;

/// <summary>
/// 로그인한 계정에 아이디/비밀번호 로그인 수단을 추가한다 (ADR 0003 연동, ADR 0005).
/// 기존 수단(예: 게스트)은 그대로 두고 행만 추가한다. 충돌하면 병합하지 않고 거절한다.
/// </summary>
public sealed partial class LinkPasswordService(
    IAccountRepository accounts,
    IPasswordHasher hasher,
    TimeProvider timeProvider,
    ILogger<LinkPasswordService> logger)
{
    public async Task<AuthResult<LinkPasswordResponse>> LinkAsync(
        long accountId, LinkPasswordRequest request, CancellationToken cancellationToken)
    {
        var username = PasswordPolicy.NormalizeUsername(request.Username);
        if (!PasswordPolicy.IsValidNewUsername(username))
        {
            return AuthResult<LinkPasswordResponse>.Failure(ErrorCode.InvalidUsername);
        }

        if (!PasswordPolicy.IsValidNewPassword(request.Password))
        {
            return AuthResult<LinkPasswordResponse>.Failure(ErrorCode.InvalidPassword);
        }

        // 충돌 여부를 먼저 조회하지 않고 바로 삽입한다. 동시에 같은 아이디로 연동해도 DB 제약이 하나만 통과시킨다(ADR 0003).
        var result = await accounts.LinkIdentityAsync(
            accountId, IdentityProvider.Password, username, hasher.Hash(request.Password), timeProvider.GetUtcNow(), cancellationToken);

        var error = result switch
        {
            LinkIdentityResult.Linked => ErrorCode.Unspecified,
            LinkIdentityResult.SubjectTaken => ErrorCode.IdentityAlreadyLinked,
            LinkIdentityResult.ProviderAlreadyLinked => ErrorCode.ProviderAlreadyLinked,
            // 세션은 살아 있지만 계정이 탈퇴했거나 정지·차단됐다. 그 세션으로는 연동할 수 없으므로 인증 실패로 본다.
            LinkIdentityResult.AccountNotFound => ErrorCode.Unauthenticated,
            _ => throw new InvalidOperationException($"처리하지 않은 연동 결과: {result}"),
        };

        LogLinkResult(logger, accountId, result);
        return error == ErrorCode.Unspecified
            ? AuthResult<LinkPasswordResponse>.Success(new LinkPasswordResponse())
            : AuthResult<LinkPasswordResponse>.Failure(error);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Password link attempted. AccountId={AccountId} Result={Result}")]
    private static partial void LogLinkResult(ILogger logger, long accountId, LinkIdentityResult result);
}
