using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using MyGame.LoginServer.Options;
using MyGame.Protocol.Common.V1;

namespace MyGame.LoginServer.Http;

public static class RateLimitPolicies
{
    public const string Login = "login";

    // RemoteIpAddress가 없는 연결(테스트 서버 등)은 한 파티션으로 묶는다.
    private const string UnknownClientKey = "unknown";

    /// <summary>
    /// 로그인 엔드포인트용 IP별 고정 윈도 리미터를 등록한다 (AGENTS.md §4.2).
    /// 리버스 프록시 뒤에 두면 RemoteIpAddress가 프록시 주소가 되므로, 그때는 ForwardedHeaders 설정이 필요하다.
    /// </summary>
    public static IServiceCollection AddLoginRateLimiter(this IServiceCollection services) =>
        services.AddRateLimiter(options =>
        {
            options.AddPolicy(Login, context =>
            {
                var limits = context.RequestServices.GetRequiredService<IOptions<LoginRateLimitOptions>>().Value;
                var clientKey = context.Connection.RemoteIpAddress?.ToString() ?? UnknownClientKey;
                return RateLimitPartition.GetFixedWindowLimiter(clientKey, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = limits.PermitLimit,
                    Window = TimeSpan.FromSeconds(limits.WindowSeconds),
                    // 대기열 없이 즉시 거절한다. 로그인 요청을 붙잡아 두면 연결만 쌓인다.
                    QueueLimit = 0,
                });
            });

            options.OnRejected = (context, _) =>
                new ValueTask(ErrorResults.From(ErrorCode.RateLimited).ExecuteAsync(context.HttpContext));
        });
}
