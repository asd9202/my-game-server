using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using MyGame.LoginServer.Accounts;
using MyGame.LoginServer.Security;
using MyGame.LoginServer.Sessions;
using MyGame.LoginServer.Tests.Support;
using MyGame.Protocol.Common.V1;
using MyGame.Protocol.Login.V1;
using static MyGame.LoginServer.Tests.Support.ProtobufHttp;

namespace MyGame.LoginServer.Tests;

/// <summary>세션 토큰 인증(Authorization: Bearer)을 Valkey 대신 가짜 세션 저장소로 검증한다.</summary>
public sealed class LinkPasswordEndpointTests(LoginServerFactory factory) : IClassFixture<LoginServerFactory>
{
    private const string LinkPath = "/v1/auth/link/password";
    private const string KnownToken = "known-session-token";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NoToken_Returns401WithUnauthenticated()
    {
        await using var app = CreateWithFakeSessions();
        using var client = app.CreateClient();

        using var response = await client.PostAsync(LinkPath, ToContent(ValidRequest()), Ct);

        await AssertUnauthenticatedAsync(response);
    }

    [Fact]
    public async Task UnknownToken_Returns401WithUnauthenticated()
    {
        await using var app = CreateWithFakeSessions();
        using var client = app.CreateClient();

        using var response = await SendAsync(client, "unknown-token", ValidRequest());

        await AssertUnauthenticatedAsync(response);
    }

    [Fact]
    public async Task OverlongToken_Returns401WithoutLookup()
    {
        await using var app = CreateWithFakeSessions();
        using var client = app.CreateClient();

        using var response = await SendAsync(client, new string('t', 1000), ValidRequest());

        await AssertUnauthenticatedAsync(response);
    }

    [Fact]
    public async Task ValidToken_ReachesHandler()
    {
        await using var app = CreateWithFakeSessions();
        using var client = app.CreateClient();

        // 인증은 통과하고, 저장소에 닿기 전 정책 검사에서 끝나는 요청으로 핸들러까지 왔는지 확인한다.
        using var response = await SendAsync(client, KnownToken, new LinkPasswordRequest { Username = "ab", Password = "long-enough-pass" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCode.InvalidUsername, (await ReadAsync<ErrorResponse>(response, Ct)).Code);
    }

    [Fact]
    public async Task HasherBusy_Returns429RateLimited()
    {
        var accounts = new FakeAccountRepository();
        await using var app = CreateWithFakeSessions(services =>
        {
            services.AddSingleton<IAccountRepository>(accounts);
            services.AddSingleton<IPasswordHasher>(new FakePasswordHasher { Busy = true });
        });
        using var client = app.CreateClient();

        using var response = await SendAsync(client, KnownToken, ValidRequest());

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal(ErrorCode.RateLimited, (await ReadAsync<ErrorResponse>(response, Ct)).Code);
        Assert.Equal(0, accounts.LinkCalls);
    }

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> CreateWithFakeSessions(
        Action<IServiceCollection>? configureServices = null)
    {
        var sessions = new FakeSessionStore();
        sessions.Created.Add((KnownToken, 1, TimeSpan.FromMinutes(1)));
        return factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<ISessionStore>(sessions);
                configureServices?.Invoke(services);
            }));
    }

    private static LinkPasswordRequest ValidRequest() => new() { Username = "alice", Password = "long-enough-pass" };

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string token, LinkPasswordRequest body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, LinkPath) { Content = ToContent(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request, Ct);
    }

    private static async Task AssertUnauthenticatedAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", Assert.Single(response.Headers.WwwAuthenticate).Scheme);
        Assert.Equal(ErrorCode.Unauthenticated, (await ReadAsync<ErrorResponse>(response, Ct)).Code);
    }
}
