using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MyGame.LoginServer.Options;
using MyGame.Protocol.Common.V1;
using MyGame.Protocol.Login.V1;
using static MyGame.LoginServer.Tests.Support.ProtobufHttp;

namespace MyGame.LoginServer.Tests;

/// <summary>
/// 저장소에 닿기 전에 끝나는 경로(요청 검증, Content-Type, 레이트 리밋)를 DB·Valkey 없이 검증한다.
/// 저장소까지 가는 경로는 Integration/GuestLoginIntegrationTests 에 있다.
/// </summary>
public sealed class GuestLoginEndpointTests(LoginServerFactory factory) : IClassFixture<LoginServerFactory>
{
    private const string GuestPath = "/v1/auth/guest";
    private const string PermitLimitKey = $"{LoginRateLimitOptions.SectionName}:{nameof(LoginRateLimitOptions.PermitLimit)}";
    private const string ForwardedEnabledKey = $"{ForwardedHeadersSettings.SectionName}:{nameof(ForwardedHeadersSettings.Enabled)}";
    private const string ForwardedNetworkKey = $"{ForwardedHeadersSettings.SectionName}:{nameof(ForwardedHeadersSettings.KnownNetworks)}:0";
    private const string ForwardLimitKey = $"{ForwardedHeadersSettings.SectionName}:{nameof(ForwardedHeadersSettings.ForwardLimit)}";
    private const string ForwardedForHeader = "X-Forwarded-For";

    // 테스트 서버가 받는 연결의 출발지(프록시 역할). 문서·테스트용 사설 대역만 쓴다.
    private static readonly IPAddress _proxyAddress = IPAddress.Parse("10.0.0.1");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task OnlyGuestId_Returns400WithInvalidRequest()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsync(GuestPath, ToContent(new GuestLoginRequest { GuestId = "abc" }), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCode.InvalidRequest, (await ReadAsync<ErrorResponse>(response, Ct)).Code);
    }

    [Fact]
    public async Task NewGuestWithoutTerms_Returns400WithTermsNotAgreed()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsync(GuestPath, ToContent(new GuestLoginRequest()), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCode.TermsNotAgreed, (await ReadAsync<ErrorResponse>(response, Ct)).Code);
    }

    [Fact]
    public async Task NonProtobufContentType_Returns415()
    {
        using var client = factory.CreateClient();
        using var content = new StringContent("{}", MediaTypeHeaderValue.Parse("application/json"));

        using var response = await client.PostAsync(GuestPath, content, Ct);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task OverRateLimit_Returns429WithRateLimited()
    {
        await using var limited = factory.WithWebHostBuilder(builder => builder.UseSetting(PermitLimitKey, "1"));
        using var client = limited.CreateClient();
        // 저장소에 닿지 않는 요청으로 허용량(1)을 소진한다.
        using var first = await client.PostAsync(GuestPath, ToContent(new GuestLoginRequest()), Ct);

        using var second = await client.PostAsync(GuestPath, ToContent(new GuestLoginRequest()), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, first.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.Equal(ErrorCode.RateLimited, (await ReadAsync<ErrorResponse>(second, Ct)).Code);
    }

    [Fact]
    public async Task TrustedProxy_RateLimitsEachForwardedClientSeparately()
    {
        await using var proxied = CreateBehindProxy(trustedNetwork: "10.0.0.0/8");
        using var client = proxied.CreateClient();

        using var clientA1 = await PostFromAsync(client, "203.0.113.1");
        using var clientB1 = await PostFromAsync(client, "203.0.113.2");
        using var clientA2 = await PostFromAsync(client, "203.0.113.1");

        // 같은 프록시를 거쳐도 클라이언트 IP별로 따로 센다.
        Assert.Equal(HttpStatusCode.BadRequest, clientA1.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, clientB1.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, clientA2.StatusCode);
    }

    [Fact]
    public async Task UntrustedProxy_IgnoresForwardedHeader()
    {
        await using var proxied = CreateBehindProxy(trustedNetwork: "192.168.0.0/16");
        using var client = proxied.CreateClient();

        using var first = await PostFromAsync(client, "203.0.113.1");
        using var second = await PostFromAsync(client, "203.0.113.2");

        // 신뢰하지 않는 곳에서 온 X-Forwarded-For로 IP를 바꿔 리밋을 우회할 수 없어야 한다.
        Assert.Equal(HttpStatusCode.BadRequest, first.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
    }

    [Fact]
    public async Task TwoTrustedProxyHops_WithForwardLimit2_RestoresOriginalClient()
    {
        // 클라이언트 → 중간 프록시(10.1.1.1) → 앞단 프록시(10.0.0.1) → 앱. 두 프록시 모두 10.0.0.0/8에 속한다.
        await using var proxied = CreateBehindProxy(trustedNetwork: "10.0.0.0/8", forwardLimit: 2);
        using var client = proxied.CreateClient();

        using var clientA1 = await PostFromAsync(client, "203.0.113.1, 10.1.1.1");
        using var clientB1 = await PostFromAsync(client, "203.0.113.2, 10.1.1.1");
        using var clientA2 = await PostFromAsync(client, "203.0.113.1, 10.1.1.1");

        // 같은 중간 프록시를 거쳐도 원래 클라이언트별로 따로 센다.
        Assert.Equal(HttpStatusCode.BadRequest, clientA1.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, clientB1.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, clientA2.StatusCode);
    }

    [Fact]
    public async Task Startup_ForwardedHeadersEnabledWithoutNetworks_Fails()
    {
        await using var invalid = factory.WithWebHostBuilder(builder => builder.UseSetting(ForwardedEnabledKey, "true"));

        Assert.Throws<OptionsValidationException>(() => invalid.CreateClient());
    }

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> CreateBehindProxy(
        string trustedNetwork, int forwardLimit = 1) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting(PermitLimitKey, "1");
            builder.UseSetting(ForwardLimitKey, forwardLimit.ToString(System.Globalization.CultureInfo.InvariantCulture));
            builder.UseSetting(ForwardedEnabledKey, "true");
            builder.UseSetting(ForwardedNetworkKey, trustedNetwork);
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(new RemoteAddressStartupFilter(_proxyAddress)));
        });

    private static async Task<HttpResponseMessage> PostFromAsync(HttpClient client, string forwardedFor)
    {
        // 저장소에 닿지 않는 요청(약관 미동의 → 400)으로 레이트 리밋만 확인한다.
        using var request = new HttpRequestMessage(HttpMethod.Post, GuestPath) { Content = ToContent(new GuestLoginRequest()) };
        request.Headers.Add(ForwardedForHeader, forwardedFor);
        return await client.SendAsync(request, Ct);
    }

    /// <summary>TestServer 연결에는 원격 주소가 없으므로, 파이프라인 맨 앞에서 프록시 주소를 넣어 준다.</summary>
    private sealed class RemoteAddressStartupFilter(IPAddress address) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = address;
                return nextMiddleware(context);
            });
            next(app);
        };
    }
}
