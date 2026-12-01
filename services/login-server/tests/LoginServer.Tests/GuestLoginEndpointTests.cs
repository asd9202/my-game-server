using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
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
}
