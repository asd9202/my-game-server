using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using MyGame.LoginServer.Accounts;
using MyGame.LoginServer.Security;
using MyGame.LoginServer.Tests.Support;
using MyGame.Protocol.Common.V1;
using MyGame.Protocol.Login.V1;
using static MyGame.LoginServer.Tests.Support.ProtobufHttp;

namespace MyGame.LoginServer.Tests;

/// <summary>
/// 저장소에 닿기 전에 끝나는 경로(입력 검증, Content-Type)를 DB·Valkey 없이 검증한다.
/// 저장소까지 가는 경로는 Integration/PasswordLoginIntegrationTests 에 있다.
/// </summary>
public sealed class PasswordLoginEndpointTests(LoginServerFactory factory) : IClassFixture<LoginServerFactory>
{
    private const string PasswordPath = "/v1/auth/password";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task MalformedUsername_Returns400WithInvalidUsername()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsync(
            PasswordPath, ToContent(new PasswordLoginRequest { Username = "not valid!", Password = "whatever-pass" }), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCode.InvalidUsername, (await ReadAsync<ErrorResponse>(response, Ct)).Code);
    }

    [Fact]
    public async Task EmptyPassword_Returns400WithInvalidPassword()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsync(
            PasswordPath, ToContent(new PasswordLoginRequest { Username = "alice" }), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCode.InvalidPassword, (await ReadAsync<ErrorResponse>(response, Ct)).Code);
    }

    [Fact]
    public async Task HasherBusy_Returns429RateLimited()
    {
        // 해시 대기열이 꽉 차 차례를 얻지 못하면 500이 아니라 "잠시 후 다시 시도"(429)여야 한다.
        var accounts = new FakeAccountRepository();
        await using var app = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IAccountRepository>(accounts);
            services.AddSingleton<IPasswordHasher>(new FakePasswordHasher { Busy = true });
        }));
        using var client = app.CreateClient();

        using var response = await client.PostAsync(
            PasswordPath, ToContent(new PasswordLoginRequest { Username = "alice", Password = "long-enough-pass", AgreeTerms = true }), Ct);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal(ErrorCode.RateLimited, (await ReadAsync<ErrorResponse>(response, Ct)).Code);
        // 해시는 DB에 쓰기 전에 계산하므로 아무것도 만들어지지 않는다.
        Assert.Empty(accounts.Created);
    }

    [Fact]
    public async Task StrayBearerHeader_IsIgnoredByUnauthenticatedEndpoint()
    {
        // 이 팩토리의 Valkey는 닿지 않는 주소다. 인증 핸들러가 이 요청에서 돌면 세션 조회가 실패해 500이 된다.
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, PasswordPath)
        {
            Content = ToContent(new PasswordLoginRequest { Username = "not valid!", Password = "whatever-pass" }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "stale-token");

        using var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCode.InvalidUsername, (await ReadAsync<ErrorResponse>(response, Ct)).Code);
    }

    [Fact]
    public async Task NonProtobufContentType_Returns415()
    {
        using var client = factory.CreateClient();
        using var content = new StringContent("{}", MediaTypeHeaderValue.Parse("application/json"));

        using var response = await client.PostAsync(PasswordPath, content, Ct);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task MalformedBody_Returns400()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsync(PasswordPath, ToContent([0xFF, 0xFF, 0xFF]), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
