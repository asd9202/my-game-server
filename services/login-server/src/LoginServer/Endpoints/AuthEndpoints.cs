using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using MyGame.LoginServer.Auth;
using MyGame.LoginServer.Http;
using MyGame.LoginServer.Protobuf;
using MyGame.Protocol.Common.V1;
using MyGame.Protocol.Login.V1;

namespace MyGame.LoginServer.Endpoints;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/auth");

        // 400은 두 가지다: 요청 내용 오류(INVALID_REQUEST, TERMS_NOT_AGREED 등)는 ErrorResponse 바디가 있고,
        // protobuf 역직렬화 실패는 바인딩 단계에서 바디 없이 400만 응답한다.
        group.MapProtobufPost<GuestLoginRequest, GuestLoginResponse>("/guest", GuestLoginAsync)
            .ProducesErrors(
                StatusCodes.Status400BadRequest,
                StatusCodes.Status401Unauthorized,
                StatusCodes.Status403Forbidden,
                StatusCodes.Status429TooManyRequests)
            .RequireRateLimiting(RateLimitPolicies.Login);

        group.MapProtobufPost<PasswordLoginRequest, PasswordLoginResponse>("/password", PasswordLoginAsync)
            .ProducesErrors(
                StatusCodes.Status400BadRequest,
                StatusCodes.Status401Unauthorized,
                StatusCodes.Status403Forbidden,
                StatusCodes.Status429TooManyRequests)
            .RequireRateLimiting(RateLimitPolicies.Login);

        // 연동도 Argon2id 해시를 계산하므로 같은 레이트 리밋을 건다. 리밋은 인증보다 먼저 확인된다.
        group.MapProtobufPost<LinkPasswordRequest, LinkPasswordResponse>("/link/password", LinkPasswordAsync)
            .ProducesErrors(
                StatusCodes.Status400BadRequest,
                StatusCodes.Status401Unauthorized,
                StatusCodes.Status409Conflict,
                StatusCodes.Status429TooManyRequests)
            .RequireRateLimiting(RateLimitPolicies.Login)
            .RequireSession();

        return app;
    }

    private static async Task<Results<ProtobufResult<GuestLoginResponse>, ProtobufResult<ErrorResponse>>> GuestLoginAsync(
        ProtobufBody<GuestLoginRequest> body,
        GuestLoginService service,
        CancellationToken cancellationToken) =>
        ToHttpResult(await service.LoginAsync(body.Message, cancellationToken));

    private static async Task<Results<ProtobufResult<PasswordLoginResponse>, ProtobufResult<ErrorResponse>>> PasswordLoginAsync(
        ProtobufBody<PasswordLoginRequest> body,
        PasswordLoginService service,
        CancellationToken cancellationToken) =>
        ToHttpResult(await service.LoginAsync(body.Message, cancellationToken));

    private static async Task<Results<ProtobufResult<LinkPasswordResponse>, ProtobufResult<ErrorResponse>>> LinkPasswordAsync(
        ProtobufBody<LinkPasswordRequest> body,
        ClaimsPrincipal user,
        LinkPasswordService service,
        CancellationToken cancellationToken) =>
        ToHttpResult(await service.LinkAsync(SessionAuthentication.GetAccountId(user), body.Message, cancellationToken));

    private static Results<ProtobufResult<TResponse>, ProtobufResult<ErrorResponse>> ToHttpResult<TResponse>(
        AuthResult<TResponse> result)
        where TResponse : class, Google.Protobuf.IMessage<TResponse> =>
        result.Response is { } response ? ProtobufResults.Ok(response) : ErrorResults.From(result.Error);

    private static RouteHandlerBuilder ProducesErrors(this RouteHandlerBuilder builder, params int[] statusCodes)
    {
        foreach (var statusCode in statusCodes)
        {
            builder.Produces<ErrorResponse>(statusCode, ProtobufMediaType.Value);
        }

        return builder;
    }
}
