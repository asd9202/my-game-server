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
