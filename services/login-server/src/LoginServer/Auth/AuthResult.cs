using MyGame.Protocol.Common.V1;

namespace MyGame.LoginServer.Auth;

/// <summary>로그인·연동 결과. 성공이면 <see cref="Response"/>, 실패면 <see cref="Error"/>만 채워진다.</summary>
public sealed record AuthResult<TResponse>
    where TResponse : class
{
    private AuthResult(TResponse? response, ErrorCode error)
    {
        Response = response;
        Error = error;
    }

    public TResponse? Response { get; }

    public ErrorCode Error { get; }

    public static AuthResult<TResponse> Success(TResponse response) => new(response, ErrorCode.Unspecified);

    public static AuthResult<TResponse> Failure(ErrorCode error) => new(null, error);
}
