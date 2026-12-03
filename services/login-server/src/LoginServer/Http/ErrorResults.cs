using MyGame.LoginServer.Protobuf;
using MyGame.Protocol.Common.V1;

namespace MyGame.LoginServer.Http;

/// <summary>공통 <see cref="ErrorCode"/>를 HTTP 상태 코드 + protobuf <see cref="ErrorResponse"/> 바디로 바꾼다.</summary>
public static class ErrorResults
{
    public static ProtobufResult<ErrorResponse> From(ErrorCode code) =>
        new(new ErrorResponse { Code = code }, StatusCodeFor(code));

    public static int StatusCodeFor(ErrorCode code) => code switch
    {
        ErrorCode.InvalidRequest or ErrorCode.TermsNotAgreed
            or ErrorCode.InvalidUsername or ErrorCode.InvalidPassword => StatusCodes.Status400BadRequest,
        ErrorCode.InvalidCredentials or ErrorCode.Unauthenticated => StatusCodes.Status401Unauthorized,
        ErrorCode.AccountSuspended or ErrorCode.AccountBanned or ErrorCode.IdentityLocked => StatusCodes.Status403Forbidden,
        // 요청 자체는 올바르지만 현재 상태(이미 연결된 수단)와 충돌한다.
        ErrorCode.IdentityAlreadyLinked or ErrorCode.ProviderAlreadyLinked => StatusCodes.Status409Conflict,
        ErrorCode.RateLimited => StatusCodes.Status429TooManyRequests,
        // 매핑을 빠뜨린 코드는 클라이언트 잘못으로 볼 근거가 없으므로 서버 오류로 둔다.
        _ => StatusCodes.Status500InternalServerError,
    };
}
