using MyGame.Protocol.Common.V1;
using MyGame.Protocol.Login.V1;

namespace MyGame.LoginServer.Auth;

/// <summary>게스트 로그인 결과. 성공이면 <see cref="Response"/>, 실패면 <see cref="Error"/>만 채워진다.</summary>
public sealed record GuestLoginResult
{
    private GuestLoginResult(GuestLoginResponse? response, ErrorCode error)
    {
        Response = response;
        Error = error;
    }

    public GuestLoginResponse? Response { get; }

    public ErrorCode Error { get; }

    public static GuestLoginResult Success(GuestLoginResponse response) => new(response, ErrorCode.Unspecified);

    public static GuestLoginResult Failure(ErrorCode error) => new(null, error);
}
