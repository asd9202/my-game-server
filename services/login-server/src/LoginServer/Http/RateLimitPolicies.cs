using System.Net;
using System.Net.Sockets;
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

    // IPv6는 보통 가입자 한 명(회선 하나)에게 /64 대역을 통째로 준다. 주소 전체로 세면 그 안에서 주소만 바꿔
    // 리밋을 우회할 수 있으므로 앞 64비트(8바이트)만 남겨 같은 가입자를 한 파티션으로 묶는다.
    private const int Ipv6PrefixBytes = 8;
    private const int Ipv6PrefixBits = Ipv6PrefixBytes * 8;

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
                var clientKey = PartitionKeyFor(context.Connection.RemoteIpAddress);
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

    /// <summary>
    /// 레이트 리밋 파티션 키. IPv4는 주소 그대로, IPv6는 /64 프리픽스로 묶는다.
    /// 듀얼 스택 소켓이 IPv4 클라이언트를 <c>::ffff:a.b.c.d</c>(IPv4-mapped)로 보고하는 경우도 IPv4로 되돌려
    /// 같은 클라이언트가 두 가지 키로 나뉘지 않게 한다.
    /// </summary>
    public static string PartitionKeyFor(IPAddress? address)
    {
        if (address is null)
        {
            return UnknownClientKey;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return address.ToString();
        }

        var bytes = address.GetAddressBytes();
        bytes.AsSpan(Ipv6PrefixBytes).Clear();
        return $"{new IPAddress(bytes)}/{Ipv6PrefixBits}";
    }
}
