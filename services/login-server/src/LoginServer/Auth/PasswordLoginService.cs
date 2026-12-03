using Microsoft.Extensions.Options;
using MyGame.LoginServer.Accounts;
using MyGame.LoginServer.Options;
using MyGame.LoginServer.Security;
using MyGame.Protocol.Common.V1;
using MyGame.Protocol.Login.V1;

namespace MyGame.LoginServer.Auth;

/// <summary>
/// 아이디/비밀번호 로그인 (ADR 0005). 아이디에 연결된 계정이 있으면 비밀번호를 검증해 로그인하고,
/// 없으면 계정을 만들어 이 아이디를 로그인 수단으로 연결한 뒤 바로 로그인한다(가입과 로그인을 요청 한 번으로).
/// </summary>
public sealed partial class PasswordLoginService(
    IAccountRepository accounts,
    IPasswordHasher hasher,
    LoginFinalizer finalizer,
    TimeProvider timeProvider,
    IOptions<PasswordLoginOptions> options,
    ILogger<PasswordLoginService> logger)
{
    // 동시 가입 경쟁에서 먼저 만든 계정이 보상 삭제로 사라졌을 때 생성을 다시 시도하는 횟수(처음 시도 포함).
    // 그 상황은 세션 저장소 장애 때만 생기므로 한 번만 더 해 보고, 그래도 안 되면 장애로 보고 실패시킨다.
    private const int MaxCreateAttempts = 2;
    // 허수 해시의 원문 길이. 원문은 버리므로 값 자체는 의미가 없다.
    private const int DecoyPasswordBytes = 16;

    private readonly int _maxFailedAttempts = options.Value.MaxFailedAttempts;
    private readonly TimeSpan _lockout = TimeSpan.FromSeconds(options.Value.LockoutSeconds);

    // 존재하지 않는 비밀번호로 만든 해시. 탈퇴 계정도 검증 한 번만큼 시간을 쓰게 해, 응답 시간으로 탈퇴 여부가 드러나지 않게 한다.
    // 처음 쓸 때 한 번만 만든다. 동시에 처음 쓰면 두 번 만들어질 수 있지만 어느 쪽을 써도 결과는 같다.
    private Task<string>? _decoyHash;

    public async Task<AuthResult<PasswordLoginResponse>> LoginAsync(
        PasswordLoginRequest request, CancellationToken cancellationToken)
    {
        var username = PasswordPolicy.NormalizeUsername(request.Username);
        // 저장 형식에 맞지 않는 아이디는 있을 수도, 만들 수도 없다. DB를 조회하지 않고 거절한다.
        if (!PasswordPolicy.IsStoredUsernameFormat(username))
        {
            return Failure(ErrorCode.InvalidUsername);
        }

        if (!PasswordPolicy.IsWithinMaxLength(request.Password))
        {
            return Failure(ErrorCode.InvalidPassword);
        }

        var identity = await accounts.FindIdentityAsync(IdentityProvider.Password, username, cancellationToken);
        return identity is null
            ? await CreateAsync(username, request, cancellationToken)
            : await LoginExistingAsync(username, request.Password, identity, cancellationToken);
    }

    private async Task<AuthResult<PasswordLoginResponse>> CreateAsync(
        string username, PasswordLoginRequest request, CancellationToken cancellationToken)
    {
        // 약관보다 정책을 먼저 확인한다. 약관에 동의하고 다시 보냈는데 그제서야 아이디가 잘못됐다고 하면 유저가 두 번 고쳐야 한다.
        if (!PasswordPolicy.IsValidNewUsername(username))
        {
            return Failure(ErrorCode.InvalidUsername);
        }

        if (!PasswordPolicy.IsValidNewPassword(request.Password))
        {
            return Failure(ErrorCode.InvalidPassword);
        }

        if (!request.AgreeTerms)
        {
            return Failure(ErrorCode.TermsNotAgreed);
        }

        var now = timeProvider.GetUtcNow();
        var credentialHash = await hasher.HashAsync(request.Password, cancellationToken);
        long accountId;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                accountId = await accounts.CreateAccountWithIdentityAsync(
                    IdentityProvider.Password, username, credentialHash, now, request.AgreeMarketing, cancellationToken);
                break;
            }
            catch (DuplicateIdentityException)
            {
                // 조회와 생성 사이에 같은 아이디로 다른 요청이 먼저 계정을 만들었다. "먼저 조회한 뒤 삽입"의 빈틈은
                // PK 제약이 막아 주므로, 여기서는 이미 있는 계정에 대한 로그인 시도로 다시 처리한다(비밀번호가 다르면 실패).
                var existing = await accounts.FindIdentityAsync(IdentityProvider.Password, username, cancellationToken);
                if (existing is not null)
                {
                    return await LoginExistingAsync(username, request.Password, existing, cancellationToken);
                }

                // 먼저 만든 쪽이 세션 발급에 실패해 보상 삭제까지 끝냈다. 아이디가 다시 비었으므로 이 요청이 생성을 한 번 더 시도한다.
                // 그대로 예외를 던지면 클라이언트가 다시 보내면 성공할 요청이 500이 된다.
                if (attempt >= MaxCreateAttempts)
                {
                    throw;
                }

                LogConcurrentCreateRetried(logger);
            }
        }

        // 세션을 못 만들면 유저는 결과를 받지 못하고 아이디만 선점된 채 남는다. 그때는 계정을 지운다.
        var session = await finalizer.IssueSessionForNewAccountAsync(accountId, now, cancellationToken);
        LogPasswordAccountCreated(logger, accountId);
        var response = ToResponse(session);
        response.IsNewAccount = true;
        return AuthResult<PasswordLoginResponse>.Success(response);
    }

    private async Task<AuthResult<PasswordLoginResponse>> LoginExistingAsync(
        string username, string password, AccountIdentity identity, CancellationToken cancellationToken)
    {
        // 탈퇴한 계정도 "비밀번호가 틀림"과 같은 응답을 준다(게스트와 같은 규칙). 탈퇴한 아이디는 재사용할 수 없다(V0001).
        // 응답 시간도 맞춘다. 검증 없이 바로 돌려주면 활성 계정(해시 검증 수십 ms)보다 훨씬 빨라 시간만으로 탈퇴 여부가 드러난다.
        // 결과는 보지 않고, 실패 기록도 하지 않는다(탈퇴 계정은 잠글 대상이 아니다).
        if (identity.DeletedAt is not null)
        {
            _ = await hasher.VerifyAsync(password, await GetDecoyHashAsync(), cancellationToken);
            LogPasswordLoginRejected(logger, identity.AccountId, ErrorCode.InvalidCredentials);
            return Failure(ErrorCode.InvalidCredentials);
        }

        var now = timeProvider.GetUtcNow();
        // 잠금 확인을 비밀번호 검증보다 먼저 한다. 잠긴 동안 Argon2id 비용을 쓰지 않고,
        // 잠긴 동안에도 "맞았는지 틀렸는지"가 응답으로 드러나 대입이 계속되는 것을 막는다.
        // 이 확인은 조회 시점 값이라, 잠기기 직전에 동시에 들어온 요청들은 검증까지 간다(동시성만큼의 추가 시도).
        // 그 요청들이 잠금을 연장·초기화하지 않도록 실패 기록 SQL이 잠긴 행을 건드리지 않는다(ADR 0005).
        if (identity.LockedUntil > now)
        {
            LogPasswordLoginRejected(logger, identity.AccountId, ErrorCode.IdentityLocked);
            return Failure(ErrorCode.IdentityLocked);
        }

        if (!await hasher.VerifyAsync(password, identity.CredentialHash, cancellationToken))
        {
            var locked = await accounts.RecordFailedLoginAsync(
                IdentityProvider.Password, username, _maxFailedAttempts, now, now + _lockout, cancellationToken);
            if (locked)
            {
                LogPasswordIdentityLocked(logger, identity.AccountId);
            }

            LogPasswordLoginRejected(logger, identity.AccountId, ErrorCode.InvalidCredentials);
            return Failure(ErrorCode.InvalidCredentials);
        }

        // 계정 상태는 비밀번호가 맞은 뒤에 알려 준다. 비밀번호를 모르는 사람에게 정지 여부를 드러내지 않기 위해서다.
        var statusError = LoginFinalizer.CheckStatus(identity, now);
        if (statusError != ErrorCode.Unspecified)
        {
            LogPasswordLoginRejected(logger, identity.AccountId, statusError);
            return Failure(statusError);
        }

        // 세션을 먼저 발급하고 나서 로그인 시각을 기록한다(실패 횟수 초기화 포함). 세션 발급이 실패한 시도를 성공으로 남기지 않는다.
        var session = await finalizer.IssueSessionAsync(identity.AccountId, now, cancellationToken);
        await accounts.RecordLoginAsync(identity.AccountId, IdentityProvider.Password, username, now, cancellationToken);
        LogPasswordLoggedIn(logger, identity.AccountId);
        return AuthResult<PasswordLoginResponse>.Success(ToResponse(session));
    }

    // 처음 요청이 취소돼도 캐시된 작업이 취소 상태로 남지 않도록 요청 토큰은 넘기지 않는다.
    private Task<string> GetDecoyHashAsync() =>
        _decoyHash ??= hasher.HashAsync(RandomTokens.Create(DecoyPasswordBytes), CancellationToken.None);

    private static AuthResult<PasswordLoginResponse> Failure(ErrorCode error) => AuthResult<PasswordLoginResponse>.Failure(error);

    private static PasswordLoginResponse ToResponse(IssuedSession session) => new()
    {
        SessionToken = session.Token,
        SessionExpiresAtUnixMs = session.ExpiresAtUnixMs,
        GatewayEndpoint = session.GatewayEndpoint,
    };

    // 아이디·비밀번호·토큰은 로그에 남기지 않고 account_id만 남긴다 (AGENTS.md §4.3).
    [LoggerMessage(Level = LogLevel.Debug, Message = "Password account created. AccountId={AccountId}")]
    private static partial void LogPasswordAccountCreated(ILogger logger, long accountId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Password login succeeded. AccountId={AccountId}")]
    private static partial void LogPasswordLoggedIn(ILogger logger, long accountId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Password login rejected. AccountId={AccountId} Error={Error}")]
    private static partial void LogPasswordLoginRejected(ILogger logger, long accountId, ErrorCode error);

    // 세션 저장소 장애가 겹쳐야 생기는 드문 경로라 운영에서 보이도록 Warning으로 남긴다.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Concurrently created password account was rolled back; retrying account creation.")]
    private static partial void LogConcurrentCreateRetried(ILogger logger);

    // 잠금은 대입 공격의 신호일 수 있고 요청마다 생기지 않으므로 운영에서 보이도록 Information으로 남긴다.
    [LoggerMessage(Level = LogLevel.Information, Message = "Password identity locked after repeated failures. AccountId={AccountId}")]
    private static partial void LogPasswordIdentityLocked(ILogger logger, long accountId);
}
