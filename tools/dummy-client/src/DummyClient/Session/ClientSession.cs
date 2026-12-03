using MyGame.DummyClient.Network;
using MyGame.Protocol.Login.V1;

namespace MyGame.DummyClient.Session;

/// <summary>
/// 유저 한 명의 클라이언트 상태와 기능. 대화형 모드와 시나리오 모드가 모두 이 클래스를 호출하므로
/// 기능 구현은 여기 한 곳에만 둔다(AGENTS.md §2 dummy-client).
/// </summary>
/// <remarks>
/// 새 로그인 수단(아이디/비밀번호, 소셜)은 <c>LoginWith...Async</c> 메서드를 추가해 요청을 만들고 <see cref="LoginApiClient"/>로 보낸 뒤,
/// 성공 응답의 공통 필드를 <see cref="CompleteLogin"/>에 넘기면 된다. 계정 연동은 로그인된 <see cref="Auth"/>의 세션 토큰을 쓴다.
/// </remarks>
public sealed class ClientSession(LoginApiClient loginApi, IGuestCredentialStore guestCredentials, string profile, TimeProvider timeProvider)
{
    private int _savingCredential;

    public string Profile => profile;

    /// <summary>
    /// 새 게스트의 자격 증명을 저장하는 중인지. 다른 스레드(Ctrl+C 처리기)에서 읽는다.
    /// 이때 프로세스가 끝나면 서버에서 한 번만 주는 비밀값을 잃으므로, 강제 종료를 저장이 끝날 때까지 미루는 데 쓴다.
    /// </summary>
    public bool IsSavingCredential => Volatile.Read(ref _savingCredential) > 0;

    /// <summary>현재 세션. 로그인하지 않았거나 마지막 로그인 시도가 실패했으면 null.</summary>
    public AuthSession? Auth { get; private set; }

    /// <summary>세션이 있고 아직 만료되지 않았는지. 서버 쪽 세션이 지워졌는지는 알 수 없다.</summary>
    [System.Diagnostics.CodeAnalysis.MemberNotNullWhen(true, nameof(Auth))]
    public bool IsLoggedIn => Auth is not null && Auth.ExpiresAt > timeProvider.GetUtcNow();

    public Task<GuestCredential?> FindStoredGuestAsync(CancellationToken cancellationToken) =>
        guestCredentials.FindAsync(profile, cancellationToken);

    public Task<bool> ForgetStoredGuestAsync(CancellationToken cancellationToken) =>
        guestCredentials.RemoveAsync(profile, cancellationToken);

    /// <summary>
    /// 게스트 로그인. 저장된 자격 증명이 있으면 그것으로 재로그인하고, 없으면(또는 <see cref="GuestLoginOptions.CreateNew"/>) 새 게스트를 만든다.
    /// </summary>
    public async Task<LoginOutcome> LoginAsGuestAsync(GuestLoginOptions options, CancellationToken cancellationToken)
    {
        var stored = options.CreateNew ? null : await guestCredentials.FindAsync(profile, cancellationToken);
        var request = stored is null
            ? new GuestLoginRequest { AgreeTerms = options.AgreeTerms, AgreeMarketing = options.AgreeMarketing }
            : new GuestLoginRequest { GuestId = stored.GuestId, GuestSecret = stored.GuestSecret };

        // 요청을 보내기 직전에 이전 세션을 버린다. 실패·통신 오류 뒤에도 이전 세션이 남아 있으면 'status'가
        // 방금 실패한 로그인과 다른 계정을 "로그인됨"으로 보여 줘 테스트 결과를 오해하게 된다.
        // (자격 증명 파일을 읽지 못한 경우처럼 요청을 보내기 전에 실패하면 기존 세션은 그대로 둔다.)
        Auth = null;
        var result = await loginApi.GuestLoginAsync(request, cancellationToken);
        if (!result.IsSuccess)
        {
            // 401(INVALID_CREDENTIALS)이어도 저장된 값을 지우지 않는다. 서버를 잘못 가리켰거나 DB를 초기화한 경우일 수 있으니
            // 사용자가 확인하고 'guest forget'으로 직접 지우게 한다.
            return LoginOutcome.Failed(result.Failure);
        }

        var response = result.Response;
        // 세션을 먼저 반영한다. 아래 저장이 실패해도 이미 받은 세션으로 이번 실행 동안은 계속 테스트할 수 있다.
        var outcome = CompleteLogin(
            LoginMethod.Guest, response.SessionToken, response.SessionExpiresAtUnixMs, response.GatewayEndpoint, response.IsNewAccount);

        if (response.IsNewAccount)
        {
            // 서버는 비밀값 원문을 이 응답에서 한 번만 준다. 저장하지 않으면 이 게스트로는 다시 로그인할 수 없다.
            // 이 경우를 일반 파일 오류와 구분해 알리고, 취소는 저장 도중이라도 끝까지 마치도록 None을 쓴다.
            Interlocked.Increment(ref _savingCredential);
            try
            {
                await guestCredentials.SaveAsync(
                    profile, new GuestCredential(response.GuestId, response.GuestSecret), CancellationToken.None);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                throw new GuestCredentialSaveException(response.GuestId, ex);
            }
            finally
            {
                Interlocked.Decrement(ref _savingCredential);
            }
        }

        return outcome;
    }

    /// <summary>
    /// 아이디/비밀번호 로그인. 서버는 아이디에 연결된 계정이 없으면 새 계정을 만들어 로그인시키고, 있으면 비밀번호를 검증한다(ADR 0005).
    /// 비밀번호는 서버에만 보내고 로컬에 저장하지 않는다.
    /// </summary>
    public async Task<LoginOutcome> LoginWithPasswordAsync(
        string username, string password, PasswordLoginOptions options, CancellationToken cancellationToken)
    {
        var request = new PasswordLoginRequest
        {
            Username = username,
            Password = password,
            AgreeTerms = options.AgreeTerms,
            AgreeMarketing = options.AgreeMarketing,
        };

        // 게스트 로그인과 같은 이유로 요청 직전에 이전 세션을 버린다.
        Auth = null;
        var result = await loginApi.PasswordLoginAsync(request, cancellationToken);
        if (!result.IsSuccess)
        {
            return LoginOutcome.Failed(result.Failure);
        }

        var response = result.Response;
        return CompleteLogin(
            LoginMethod.Password, response.SessionToken, response.SessionExpiresAtUnixMs, response.GatewayEndpoint, response.IsNewAccount);
    }

    /// <summary>
    /// 로그인한 계정에 아이디/비밀번호 로그인 수단을 연동한다(ADR 0003). 성공해도 현재 세션은 그대로다.
    /// 로그인하지 않았거나 세션이 만료됐으면 서버에 보내지 않고 <see cref="InvalidOperationException"/>을 던진다.
    /// </summary>
    public async Task<LoginApiFailure?> LinkPasswordAsync(string username, string password, CancellationToken cancellationToken)
    {
        if (!IsLoggedIn)
        {
            throw new InvalidOperationException("로그인한 상태에서만 연동할 수 있습니다.");
        }

        var result = await loginApi.LinkPasswordAsync(
            Auth.SessionToken, new LinkPasswordRequest { Username = username, Password = password }, cancellationToken);
        return result.Failure;
    }

    /// <summary>로컬 세션만 버린다. 서버 세션은 TTL로 만료된다(로그아웃 API는 아직 없다).</summary>
    public void Logout() => Auth = null;

    // 수단별 응답에서 꺼낸 공통 필드(세션 토큰·만료·게이트웨이 주소)로 세션 상태를 갱신한다.
    // 서버의 "수단 검증 이후 공통 단계"(ADR 0003)에 대응하는 클라이언트 쪽 공통 처리다.
    private LoginOutcome CompleteLogin(
        LoginMethod method, string sessionToken, long expiresAtUnixMs, string gatewayEndpoint, bool isNewAccount)
    {
        Auth = new AuthSession(method, sessionToken, DateTimeOffset.FromUnixTimeMilliseconds(expiresAtUnixMs), gatewayEndpoint);
        return LoginOutcome.Succeeded(Auth, isNewAccount);
    }
}
