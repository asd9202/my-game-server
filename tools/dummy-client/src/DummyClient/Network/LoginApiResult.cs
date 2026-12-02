using System.Diagnostics.CodeAnalysis;
using System.Net;
using MyGame.Protocol.Common.V1;

namespace MyGame.DummyClient.Network;

/// <summary>
/// 로그인 서버가 실패로 응답한 내용. 바디 없는 400(역직렬화 실패)·415·413처럼 <see cref="ErrorResponse"/>가 없는
/// 응답이면 <see cref="ErrorCode"/>는 <see cref="ErrorCode.Unspecified"/>이다.
/// </summary>
public sealed record LoginApiFailure(HttpStatusCode StatusCode, ErrorCode ErrorCode)
{
    public override string ToString() => ErrorCode == ErrorCode.Unspecified
        ? $"HTTP {(int)StatusCode} {StatusCode}"
        : $"HTTP {(int)StatusCode} {StatusCode}, {ErrorCode}";
}

/// <summary>로그인 서버 호출 결과. 성공 응답과 실패 중 정확히 하나만 채워진다.</summary>
public sealed class LoginApiResult<TResponse>
    where TResponse : class
{
    private LoginApiResult(TResponse? response, LoginApiFailure? failure)
    {
        Response = response;
        Failure = failure;
    }

    public TResponse? Response { get; }

    public LoginApiFailure? Failure { get; }

    [MemberNotNullWhen(true, nameof(Response))]
    [MemberNotNullWhen(false, nameof(Failure))]
    public bool IsSuccess => Response is not null;

    public static LoginApiResult<TResponse> Success(TResponse response) => new(response, null);

    public static LoginApiResult<TResponse> Fail(LoginApiFailure failure) => new(null, failure);
}
