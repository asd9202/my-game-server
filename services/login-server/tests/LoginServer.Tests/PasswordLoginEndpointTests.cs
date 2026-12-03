using System.Net;
using System.Net.Http.Headers;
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
