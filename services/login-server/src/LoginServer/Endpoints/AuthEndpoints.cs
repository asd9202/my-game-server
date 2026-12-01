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
        group.MapProtobufPost<GuestLoginRequest, GuestLoginResponse>("/guest", GuestLoginAsync)
            // 400은 두 가지다: 요청 내용 오류(INVALID_REQUEST, TERMS_NOT_AGREED)는 ErrorResponse 바디가 있고,
            // protobuf 역직렬화 실패는 바인딩 단계에서 바디 없이 400만 응답한다.
            .Produces<ErrorResponse>(StatusCodes.Status400BadRequest, ProtobufMediaType.Value)
            .Produces<ErrorResponse>(StatusCodes.Status401Unauthorized, ProtobufMediaType.Value)
            .Produces<ErrorResponse>(StatusCodes.Status403Forbidden, ProtobufMediaType.Value)
            .Produces<ErrorResponse>(StatusCodes.Status429TooManyRequests, ProtobufMediaType.Value)
            .RequireRateLimiting(RateLimitPolicies.Login);
        return app;
    }

    private static async Task<Results<ProtobufResult<GuestLoginResponse>, ProtobufResult<ErrorResponse>>> GuestLoginAsync(
        ProtobufBody<GuestLoginRequest> body,
        GuestLoginService service,
        CancellationToken cancellationToken)
    {
        var result = await service.LoginAsync(body.Message, cancellationToken);
        if (result.Response is { } response)
        {
            return ProtobufResults.Ok(response);
        }

        return ErrorResults.From(result.Error);
    }
}
