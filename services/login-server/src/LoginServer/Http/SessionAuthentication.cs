using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using MyGame.LoginServer.Sessions;
using MyGame.Protocol.Common.V1;

namespace MyGame.LoginServer.Http;

/// <summary>
/// 세션 토큰 인증 (ADR 0003 "연동은 인증된 HTTP 요청"). <c>Authorization: Bearer &lt;session_token&gt;</c> 헤더의 토큰을
/// Valkey에서 찾아 account_id를 사용자 정보(클레임)로 넣는다. 엔드포인트는 <see cref="RequireSession{TBuilder}"/>으로 이 인증을 요구한다.
/// </summary>
public static class SessionAuthentication
{
    public const string Scheme = "Session";

    private const string AccountIdClaim = "account_id";
    private const string SuppressAutoDefaultSchemeSwitch = "Microsoft.AspNetCore.Authentication.SuppressAutoDefaultScheme";

    /// <summary>
    /// 기본 스킴으로 등록하지 않는다. 기본 스킴이면 인증 미들웨어가 모든 요청(헬스체크, 인증이 필요 없는 로그인 포함)에서
    /// 핸들러를 실행해, Authorization 헤더가 섞여 오면 Valkey를 조회하고 Valkey 장애 시 로그인까지 500이 된다.
    /// 인증이 필요한 엔드포인트만 <see cref="RequireSession{TBuilder}"/>으로 이 스킴을 지정한다.
    /// </summary>
    public static IServiceCollection AddSessionAuthentication(this IServiceCollection services)
    {
        // .NET 7부터는 스킴이 하나뿐이면 기본 스킴을 지정하지 않아도 그 스킴을 기본으로 쓴다.
        // 그러면 위에서 피하려던 "모든 요청에서 핸들러 실행"이 그대로 일어나므로 이 자동 지정을 끈다.
        AppContext.SetSwitch(SuppressAutoDefaultSchemeSwitch, true);
        services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(Scheme, configureOptions: null);
        services.AddAuthorization();
        return services;
    }

    /// <summary>이 엔드포인트에 세션 토큰 인증을 요구한다. 실패하면 401 + ErrorResponse(UNAUTHENTICATED).</summary>
    public static TBuilder RequireSession<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(policy => policy.AddAuthenticationSchemes(Scheme).RequireAuthenticatedUser());

    /// <summary>인증을 통과한 요청의 account_id. <see cref="RequireSession{TBuilder}"/>이 붙은 엔드포인트에서만 부른다.</summary>
    public static long GetAccountId(ClaimsPrincipal user) =>
        long.Parse(
            user.FindFirstValue(AccountIdClaim) ?? throw new InvalidOperationException("인증되지 않은 요청입니다."),
            CultureInfo.InvariantCulture);

    internal static ClaimsPrincipal CreatePrincipal(long accountId) =>
        new(new ClaimsIdentity([new Claim(AccountIdClaim, accountId.ToString(CultureInfo.InvariantCulture))], Scheme));
}

public sealed class SessionAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory loggerFactory,
    UrlEncoder encoder,
    ISessionStore sessions)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, loggerFactory, encoder)
{
    private const string BearerPrefix = "Bearer ";
    // 서버가 만드는 토큰(43자)보다 넉넉한 상한. 이보다 긴 값은 Valkey에 조회하지 않는다.
    private const int MaxTokenLength = 128;

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        var token = header[BearerPrefix.Length..].Trim();
        if (token.Length is 0 or > MaxTokenLength)
        {
            return AuthenticateResult.Fail("Malformed session token.");
        }

        var accountId = await sessions.FindAccountIdAsync(token, Context.RequestAborted);
        if (accountId is null)
        {
            // 토큰 값은 메시지·로그에 넣지 않는다(AGENTS.md §4.3).
            return AuthenticateResult.Fail("Unknown or expired session token.");
        }

        return AuthenticateResult.Success(new AuthenticationTicket(SessionAuthentication.CreatePrincipal(accountId.Value), Scheme.Name));
    }

    // 기본 동작은 바디 없는 401이다. 다른 실패 응답과 같이 protobuf ErrorResponse를 담아 클라이언트가 한 가지 방식으로 처리하게 한다.
    // WWW-Authenticate는 어떤 인증 방식이 필요한지 알리는 표준 헤더다(RFC 6750).
    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = "Bearer";
        return ErrorResults.From(ErrorCode.Unauthenticated).ExecuteAsync(Context);
    }
}
