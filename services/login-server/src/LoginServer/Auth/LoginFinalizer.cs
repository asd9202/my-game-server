using Microsoft.Extensions.Options;
using MyGame.LoginServer.Accounts;
using MyGame.LoginServer.Options;
using MyGame.LoginServer.Security;
using MyGame.LoginServer.Sessions;
using MyGame.Protocol.Common.V1;

namespace MyGame.LoginServer.Auth;

/// <summary>
/// 로그인 수단 검증 이후 모든 수단이 공유하는 단계 (AGENTS.md §1.3, ADR 0003):
/// 계정 상태 확인 → 세션 토큰 발급(+ 게이트웨이 주소), 그리고 신규 계정 생성 직후 세션 발급 실패 시의 보상 삭제.
/// 로그인 시각 기록은 수단별 행(last_used_at)도 함께 갱신하므로 각 서비스가 저장소를 직접 부른다.
/// </summary>
public sealed partial class LoginFinalizer(
    IAccountRepository accounts,
    ISessionStore sessions,
    IOptions<SessionTokenOptions> sessionOptions,
    IOptions<GatewayOptions> gatewayOptions,
    ILogger<LoginFinalizer> logger)
{
    // 256비트: 세션 토큰은 추측이 불가능해야 한다.
    private const int SessionTokenBytes = 32;

    private readonly TimeSpan _sessionTtl = TimeSpan.FromSeconds(sessionOptions.Value.TtlSeconds);
    private readonly string _gatewayEndpoint = gatewayOptions.Value.PublicEndpoint;

    /// <summary>로그인을 허용할 상태면 <see cref="ErrorCode.Unspecified"/>, 아니면 거절 사유.</summary>
    public static ErrorCode CheckStatus(AccountIdentity identity, DateTimeOffset now) => identity.Status switch
    {
        AccountStatus.Active => ErrorCode.Unspecified,
        // 정지 기간이 지났으면 로그인을 허용한다. status를 active로 되돌리는 처리는 제재 기능을 만들 때 함께 정한다.
        AccountStatus.Suspended when identity.SuspendedUntil <= now => ErrorCode.Unspecified,
        AccountStatus.Suspended => ErrorCode.AccountSuspended,
        AccountStatus.Banned => ErrorCode.AccountBanned,
        // 모르는 값이면 안전한 쪽(거부)으로 처리한다.
        _ => ErrorCode.AccountBanned,
    };

    public async Task<IssuedSession> IssueSessionAsync(long accountId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var token = RandomTokens.Create(SessionTokenBytes);
        await sessions.CreateAsync(token, accountId, _sessionTtl, cancellationToken);
        return new IssuedSession(token, (now + _sessionTtl).ToUnixTimeMilliseconds(), _gatewayEndpoint);
    }

    /// <summary>
    /// 방금 만든 계정에 세션을 발급한다. 실패하면 클라이언트는 로그인 결과를 받지 못해 그 계정을 쓸 수 없으므로
    /// (게스트는 비밀값을 받지 못하고, 아이디는 아무도 쓰지 않는 채로 선점된다) 계정을 지우고 원래 예외를 다시 던진다.
    /// </summary>
    public async Task<IssuedSession> IssueSessionForNewAccountAsync(
        long accountId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        try
        {
            return await IssueSessionAsync(accountId, now, cancellationToken);
        }
        catch (Exception ex)
        {
            LogSessionIssueFailedAfterCreate(logger, ex, accountId);
            await DeleteUnusedAccountQuietlyAsync(accountId);
            throw;
        }
    }

    // 보상 삭제는 이미 실패한 요청의 뒷정리다. 여기서 또 실패해도 그 예외가 원래 원인(세션 발급 실패)을 가리지 않도록
    // 삭제 실패는 로그로만 남기고 호출한 쪽이 원래 예외를 다시 던지게 한다. 지우지 못한 계정은 비활성 계정 정리 대상이 된다.
    private async Task DeleteUnusedAccountQuietlyAsync(long accountId)
    {
        try
        {
            // 요청이 취소된 경우에도 지워야 하므로 요청 토큰은 넘기지 않는다.
            await accounts.DeleteUnusedAccountAsync(accountId, CancellationToken.None);
        }
        catch (Exception ex)
        {
            LogUnusedAccountDeleteFailed(logger, ex, accountId);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Session issue failed after account creation; deleting account. AccountId={AccountId}")]
    private static partial void LogSessionIssueFailedAfterCreate(ILogger logger, Exception exception, long accountId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to delete unused account. AccountId={AccountId}")]
    private static partial void LogUnusedAccountDeleteFailed(ILogger logger, Exception exception, long accountId);
}
