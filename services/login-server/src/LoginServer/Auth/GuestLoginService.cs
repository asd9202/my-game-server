using Microsoft.Extensions.Options;
using MyGame.LoginServer.Accounts;
using MyGame.LoginServer.Options;
using MyGame.LoginServer.Security;
using MyGame.LoginServer.Sessions;
using MyGame.Protocol.Common.V1;
using MyGame.Protocol.Login.V1;

namespace MyGame.LoginServer.Auth;

/// <summary>
/// 게스트 로그인 (ADR 0003). 최초 요청이면 계정을 만들고, 이후에는 게스트 ID·비밀값으로 로그인한다.
/// HTTP와 무관한 로직만 두어 저장소를 가짜로 바꿔 단위 테스트할 수 있게 한다.
/// </summary>
public sealed partial class GuestLoginService(
    IAccountRepository accounts,
    ISessionStore sessions,
    TimeProvider timeProvider,
    IOptions<SessionTokenOptions> sessionOptions,
    IOptions<GatewayOptions> gatewayOptions,
    ILogger<GuestLoginService> logger)
{
    // 128비트: 다른 게스트와 겹치지 않을 만큼이면 충분하다(비밀이 아니라 식별자).
    private const int GuestIdBytes = 16;
    // 256비트: 비밀값과 세션 토큰은 추측이 불가능해야 한다.
    private const int GuestSecretBytes = 32;
    private const int SessionTokenBytes = 32;

    // 서버가 만드는 값(22자, 43자)보다 넉넉한 상한. 이보다 긴 입력은 해시·조회하지 않고 바로 거절한다.
    private const int MaxGuestIdLength = 64;
    private const int MaxGuestSecretLength = 128;

    private readonly TimeSpan _sessionTtl = TimeSpan.FromSeconds(sessionOptions.Value.TtlSeconds);
    private readonly string _gatewayEndpoint = gatewayOptions.Value.PublicEndpoint;

    public Task<GuestLoginResult> LoginAsync(GuestLoginRequest request, CancellationToken cancellationToken)
    {
        var hasId = request.GuestId.Length > 0;
        var hasSecret = request.GuestSecret.Length > 0;

        if (!hasId && !hasSecret)
        {
            return CreateAsync(request, cancellationToken);
        }

        if (!hasId || !hasSecret
            || request.GuestId.Length > MaxGuestIdLength
            || request.GuestSecret.Length > MaxGuestSecretLength)
        {
            return Task.FromResult(GuestLoginResult.Failure(ErrorCode.InvalidRequest));
        }

        return LoginExistingAsync(request.GuestId, request.GuestSecret, cancellationToken);
    }

    private async Task<GuestLoginResult> CreateAsync(GuestLoginRequest request, CancellationToken cancellationToken)
    {
        if (!request.AgreeTerms)
        {
            return GuestLoginResult.Failure(ErrorCode.TermsNotAgreed);
        }

        var now = timeProvider.GetUtcNow();
        var guestId = RandomTokens.Create(GuestIdBytes);
        var guestSecret = RandomTokens.Create(GuestSecretBytes);

        var accountId = await accounts.CreateGuestAccountAsync(
            guestId, GuestSecretHasher.Hash(guestSecret), now, request.AgreeMarketing, cancellationToken);

        GuestLoginResponse response;
        try
        {
            response = await IssueSessionAsync(accountId, now, cancellationToken);
        }
        catch (Exception ex)
        {
            // 세션을 못 만들면 클라이언트는 비밀값을 받지 못하므로 이 계정에는 아무도 다시 로그인할 수 없다.
            // 장애 중 재시도마다 이런 계정이 쌓이지 않도록 바로 지운다.
            LogSessionIssueFailedAfterCreate(logger, ex, accountId);
            await DeleteUnusedAccountQuietlyAsync(accountId);
            throw;
        }

        LogGuestAccountCreated(logger, accountId);
        response.GuestId = guestId;
        response.GuestSecret = guestSecret;
        response.IsNewAccount = true;
        return GuestLoginResult.Success(response);
    }

    private async Task<GuestLoginResult> LoginExistingAsync(
        string guestId, string guestSecret, CancellationToken cancellationToken)
    {
        var identity = await accounts.FindGuestAsync(guestId, cancellationToken);
        // 탈퇴한 계정도 "없는 계정"과 같은 응답을 준다. 탈퇴 여부를 따로 알릴 필요가 없다.
        if (identity is null || identity.DeletedAt is not null
            || !GuestSecretHasher.Verify(guestSecret, identity.CredentialHash))
        {
            LogGuestLoginRejected(logger, identity?.AccountId, ErrorCode.InvalidCredentials);
            return GuestLoginResult.Failure(ErrorCode.InvalidCredentials);
        }

        // 연속 실패 잠금(failed_login_count/locked_until)은 게스트에 쓰지 않는다. 256비트 비밀값은 대입으로 맞힐 수 없고,
        // 잠금을 걸면 게스트 ID만 아는 제3자가 일부러 틀려서 주인의 로그인을 막을 수 있기 때문이다.

        var now = timeProvider.GetUtcNow();
        var statusError = CheckStatus(identity, now);
        if (statusError != ErrorCode.Unspecified)
        {
            LogGuestLoginRejected(logger, identity.AccountId, statusError);
            return GuestLoginResult.Failure(statusError);
        }

        // 세션을 먼저 발급하고 나서 로그인 시각을 기록한다. 세션 발급이 실패한 시도를 "로그인함"으로 남기지 않기 위해서다.
        var response = await IssueSessionAsync(identity.AccountId, now, cancellationToken);
        await accounts.RecordGuestLoginAsync(identity.AccountId, guestId, now, cancellationToken);
        LogGuestLoggedIn(logger, identity.AccountId);
        response.GuestId = guestId;
        return GuestLoginResult.Success(response);
    }

    // 보상 삭제는 이미 실패한 요청의 뒷정리다. 여기서 또 실패해도 그 예외가 원래 원인(세션 발급 실패)을 가리지 않도록
    // 삭제 실패는 로그로만 남기고 호출한 쪽이 원래 예외를 다시 던지게 한다. 지우지 못한 계정은 비활성 게스트 정리 대상이 된다.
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

    private static ErrorCode CheckStatus(GuestIdentity identity, DateTimeOffset now) => identity.Status switch
    {
        AccountStatus.Active => ErrorCode.Unspecified,
        // 정지 기간이 지났으면 로그인을 허용한다. status를 active로 되돌리는 처리는 제재 기능을 만들 때 함께 정한다.
        AccountStatus.Suspended when identity.SuspendedUntil <= now => ErrorCode.Unspecified,
        AccountStatus.Suspended => ErrorCode.AccountSuspended,
        AccountStatus.Banned => ErrorCode.AccountBanned,
        // 모르는 값이면 안전한 쪽(거부)으로 처리한다.
        _ => ErrorCode.AccountBanned,
    };

    private async Task<GuestLoginResponse> IssueSessionAsync(
        long accountId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var token = RandomTokens.Create(SessionTokenBytes);
        await sessions.CreateAsync(token, accountId, _sessionTtl, cancellationToken);

        return new GuestLoginResponse
        {
            SessionToken = token,
            SessionExpiresAtUnixMs = (now + _sessionTtl).ToUnixTimeMilliseconds(),
            GatewayEndpoint = _gatewayEndpoint,
        };
    }

    // 토큰·게스트 ID·비밀값은 로그에 남기지 않고 account_id만 남긴다 (AGENTS.md §4.3).
    // 요청마다 찍히는 로그이므로 Debug 레벨로 둔다 (AGENTS.md §4.2.1).
    [LoggerMessage(Level = LogLevel.Debug, Message = "Guest account created. AccountId={AccountId}")]
    private static partial void LogGuestAccountCreated(ILogger logger, long accountId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Session issue failed after guest account creation; deleting account. AccountId={AccountId}")]
    private static partial void LogSessionIssueFailedAfterCreate(ILogger logger, Exception exception, long accountId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to delete unused guest account. AccountId={AccountId}")]
    private static partial void LogUnusedAccountDeleteFailed(ILogger logger, Exception exception, long accountId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Guest logged in. AccountId={AccountId}")]
    private static partial void LogGuestLoggedIn(ILogger logger, long accountId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Guest login rejected. AccountId={AccountId} Error={Error}")]
    private static partial void LogGuestLoginRejected(ILogger logger, long? accountId, ErrorCode error);
}
