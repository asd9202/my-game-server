using MyGame.LoginServer.Accounts;
using MyGame.LoginServer.Security;
using MyGame.Protocol.Common.V1;
using MyGame.Protocol.Login.V1;

namespace MyGame.LoginServer.Auth;

/// <summary>
/// 게스트 로그인 (ADR 0003). 최초 요청이면 계정을 만들고, 이후에는 게스트 ID·비밀값으로 로그인한다.
/// HTTP와 무관한 로직만 두어 저장소를 가짜로 바꿔 단위 테스트할 수 있게 한다.
/// 상태 확인·세션 발급 같은 공통 단계는 <see cref="LoginFinalizer"/>가 맡는다.
/// </summary>
public sealed partial class GuestLoginService(
    IAccountRepository accounts,
    LoginFinalizer finalizer,
    TimeProvider timeProvider,
    ILogger<GuestLoginService> logger)
{
    // 128비트: 다른 게스트와 겹치지 않을 만큼이면 충분하다(비밀이 아니라 식별자).
    private const int GuestIdBytes = 16;
    // 256비트: 비밀값은 추측이 불가능해야 한다.
    private const int GuestSecretBytes = 32;

    // 서버가 만드는 값(22자, 43자)보다 넉넉한 상한. 이보다 긴 입력은 해시·조회하지 않고 바로 거절한다.
    private const int MaxGuestIdLength = 64;
    private const int MaxGuestSecretLength = 128;

    public Task<AuthResult<GuestLoginResponse>> LoginAsync(GuestLoginRequest request, CancellationToken cancellationToken)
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
            return Task.FromResult(AuthResult<GuestLoginResponse>.Failure(ErrorCode.InvalidRequest));
        }

        return LoginExistingAsync(request.GuestId, request.GuestSecret, cancellationToken);
    }

    private async Task<AuthResult<GuestLoginResponse>> CreateAsync(GuestLoginRequest request, CancellationToken cancellationToken)
    {
        if (!request.AgreeTerms)
        {
            return AuthResult<GuestLoginResponse>.Failure(ErrorCode.TermsNotAgreed);
        }

        var now = timeProvider.GetUtcNow();
        var guestId = RandomTokens.Create(GuestIdBytes);
        var guestSecret = RandomTokens.Create(GuestSecretBytes);

        var accountId = await accounts.CreateAccountWithIdentityAsync(
            IdentityProvider.Guest, guestId, GuestSecretHasher.Hash(guestSecret), now, request.AgreeMarketing, cancellationToken);

        // 세션을 못 만들면 클라이언트는 비밀값을 받지 못하므로 이 계정에는 아무도 다시 로그인할 수 없다. 그때는 계정을 지운다.
        var session = await finalizer.IssueSessionForNewAccountAsync(accountId, now, cancellationToken);

        LogGuestAccountCreated(logger, accountId);
        var response = ToResponse(session);
        response.GuestId = guestId;
        response.GuestSecret = guestSecret;
        response.IsNewAccount = true;
        return AuthResult<GuestLoginResponse>.Success(response);
    }

    private async Task<AuthResult<GuestLoginResponse>> LoginExistingAsync(
        string guestId, string guestSecret, CancellationToken cancellationToken)
    {
        var identity = await accounts.FindIdentityAsync(IdentityProvider.Guest, guestId, cancellationToken);
        // 탈퇴한 계정도 "없는 계정"과 같은 응답을 준다. 탈퇴 여부를 따로 알릴 필요가 없다.
        if (identity is null || identity.DeletedAt is not null
            || !GuestSecretHasher.Verify(guestSecret, identity.CredentialHash))
        {
            LogGuestLoginRejected(logger, identity?.AccountId, ErrorCode.InvalidCredentials);
            return AuthResult<GuestLoginResponse>.Failure(ErrorCode.InvalidCredentials);
        }

        // 연속 실패 잠금(failed_login_count/locked_until)은 게스트에 쓰지 않는다. 256비트 비밀값은 대입으로 맞힐 수 없고,
        // 잠금을 걸면 게스트 ID만 아는 제3자가 일부러 틀려서 주인의 로그인을 막을 수 있기 때문이다.

        var now = timeProvider.GetUtcNow();
        var statusError = LoginFinalizer.CheckStatus(identity, now);
        if (statusError != ErrorCode.Unspecified)
        {
            LogGuestLoginRejected(logger, identity.AccountId, statusError);
            return AuthResult<GuestLoginResponse>.Failure(statusError);
        }

        // 세션을 먼저 발급하고 나서 로그인 시각을 기록한다. 세션 발급이 실패한 시도를 "로그인함"으로 남기지 않기 위해서다.
        var session = await finalizer.IssueSessionAsync(identity.AccountId, now, cancellationToken);
        await accounts.RecordLoginAsync(identity.AccountId, IdentityProvider.Guest, guestId, now, cancellationToken);
        LogGuestLoggedIn(logger, identity.AccountId);
        var response = ToResponse(session);
        response.GuestId = guestId;
        return AuthResult<GuestLoginResponse>.Success(response);
    }

    private static GuestLoginResponse ToResponse(IssuedSession session) => new()
    {
        SessionToken = session.Token,
        SessionExpiresAtUnixMs = session.ExpiresAtUnixMs,
        GatewayEndpoint = session.GatewayEndpoint,
    };

    // 토큰·게스트 ID·비밀값은 로그에 남기지 않고 account_id만 남긴다 (AGENTS.md §4.3).
    // 요청마다 찍히는 로그이므로 Debug 레벨로 둔다 (AGENTS.md §4.2.1).
    [LoggerMessage(Level = LogLevel.Debug, Message = "Guest account created. AccountId={AccountId}")]
    private static partial void LogGuestAccountCreated(ILogger logger, long accountId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Guest logged in. AccountId={AccountId}")]
    private static partial void LogGuestLoggedIn(ILogger logger, long accountId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Guest login rejected. AccountId={AccountId} Error={Error}")]
    private static partial void LogGuestLoginRejected(ILogger logger, long? accountId, ErrorCode error);
}
