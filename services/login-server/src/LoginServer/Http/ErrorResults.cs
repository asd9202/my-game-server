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
        ErrorCode.InvalidRequest or ErrorCode.TermsNotAgreed => StatusCodes.Status400BadRequest,
        ErrorCode.InvalidCredentials => StatusCodes.Status401Unauthorized,
        ErrorCode.AccountSuspended or ErrorCode.AccountBanned => StatusCodes.Status403Forbidden,
        ErrorCode.RateLimited => StatusCodes.Status429TooManyRequests,
        // 매핑을 빠뜨린 코드는 클라이언트 잘못으로 볼 근거가 없으므로 서버 오류로 둔다.
        _ => StatusCodes.Status500InternalServerError,
    };
}
