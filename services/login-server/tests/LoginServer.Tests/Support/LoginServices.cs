using Microsoft.Extensions.Logging.Abstractions;
using MyGame.LoginServer.Auth;
using MyGame.LoginServer.Options;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace MyGame.LoginServer.Tests.Support;

/// <summary>단위 테스트용 공통 구성. 서비스마다 같은 LoginFinalizer 설정을 반복하지 않게 한다.</summary>
internal static class LoginServices
{
    public const int TtlSeconds = 600;
    public const string GatewayEndpoint = "localhost:7000";

    public static LoginFinalizer CreateFinalizer(FakeAccountRepository accounts, FakeSessionStore sessions) =>
        new(
            accounts,
            sessions,
            MsOptions.Create(new SessionTokenOptions { TtlSeconds = TtlSeconds }),
            MsOptions.Create(new GatewayOptions { PublicEndpoint = GatewayEndpoint }),
            NullLogger<LoginFinalizer>.Instance);
}
