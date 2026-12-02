using System.Net;
using System.Text;
using MyGame.DummyClient.Network;
using MyGame.DummyClient.Tests.Support;
using MyGame.Protocol.Common.V1;
using MyGame.Protocol.Login.V1;

namespace MyGame.DummyClient.Tests.Network;

public sealed class LoginApiClientTests : IDisposable
{
    private readonly FakeLoginServer _server = new();
    private readonly HttpClient _http;
    private readonly LoginApiClient _client;

    public LoginApiClientTests()
    {
        _http = _server.CreateClient();
        _client = new LoginApiClient(_http);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _http.Dispose();
        _server.Dispose();
    }

    [Fact]
    public async Task GuestLogin_SendsProtobufToGuestEndpoint_AndParsesResponse()
    {
        var result = await _client.GuestLoginAsync(new GuestLoginRequest { AgreeTerms = true, AgreeMarketing = true }, Ct);

        Assert.True(result.IsSuccess);
        Assert.True(result.Response.IsNewAccount);
        Assert.Equal(FakeLoginServer.GatewayEndpoint, result.Response.GatewayEndpoint);

        var request = Assert.Single(_server.Requests);
        Assert.Equal(LoginApiPaths.GuestLogin, request.Path);
        Assert.Equal(ProtobufMediaType.Value, request.ContentType);
        Assert.True(request.GuestLogin!.AgreeMarketing);
    }

    [Fact]
    public async Task ErrorWithProtobufBody_ReturnsStatusAndErrorCode()
    {
        var result = await _client.GuestLoginAsync(new GuestLoginRequest { AgreeTerms = false }, Ct);

        Assert.False(result.IsSuccess);
        Assert.Equal(HttpStatusCode.BadRequest, result.Failure.StatusCode);
        Assert.Equal(ErrorCode.TermsNotAgreed, result.Failure.ErrorCode);
    }

    [Fact]
    public async Task ErrorWithoutBody_ReturnsUnspecifiedCode()
    {
        // 서버는 protobuf 역직렬화에 실패하면 바디 없이 400만 준다.
        _server.NextResponse = () => new HttpResponseMessage(HttpStatusCode.BadRequest);

        var result = await _client.GuestLoginAsync(new GuestLoginRequest(), Ct);

        Assert.Equal(new LoginApiFailure(HttpStatusCode.BadRequest, ErrorCode.Unspecified), result.Failure);
    }

    [Fact]
    public async Task ErrorWithNonProtobufBody_ReturnsUnspecifiedCode()
    {
        // 앞단 프록시가 만든 HTML 오류 페이지 같은 응답을 ErrorResponse로 해석하려 하면 안 된다.
        _server.NextResponse = () => new HttpResponseMessage(HttpStatusCode.BadGateway)
        {
            Content = new StringContent("<html>bad gateway</html>", Encoding.UTF8, "text/html"),
        };

        var result = await _client.GuestLoginAsync(new GuestLoginRequest(), Ct);

        Assert.Equal(new LoginApiFailure(HttpStatusCode.BadGateway, ErrorCode.Unspecified), result.Failure);
    }

    [Fact]
    public void CreateHttpClient_AddsTrailingSlash_SoRelativePathsAppendToBasePath()
    {
        using var http = LoginApiClient.CreateHttpClient(new Uri("http://localhost:5080/login"), TimeSpan.FromSeconds(1));

        Assert.Equal(new Uri("http://localhost:5080/login/"), http.BaseAddress);
        Assert.Equal(new Uri("http://localhost:5080/login/v1/auth/guest"), new Uri(http.BaseAddress!, LoginApiPaths.GuestLogin));
    }
}
