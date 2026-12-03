using System.Net.Http.Headers;
using Google.Protobuf;
using MyGame.Protocol.Common.V1;
using MyGame.Protocol.Login.V1;

namespace MyGame.DummyClient.Network;

/// <summary>
/// 로그인 서버 HTTP API 호출. protobuf 직렬화와 실패 응답 해석을 한 곳에서 처리하고,
/// 로그인 수단별 메서드는 경로와 메시지 타입만 정한다. 새 수단은 <see cref="PostAsync{TResponse}"/>를 쓰는 메서드 하나로 추가한다.
/// </summary>
/// <remarks>
/// 네트워크 오류(<see cref="HttpRequestException"/>)와 타임아웃(<see cref="TaskCanceledException"/>)은 그대로 던진다.
/// 서버가 응답한 실패만 <see cref="LoginApiFailure"/>로 돌려준다.
/// </remarks>
public sealed class LoginApiClient(HttpClient httpClient)
{
    /// <summary>
    /// 로그인 서버용 <see cref="HttpClient"/>를 만든다. BaseAddress가 '/'로 끝나야 상대 경로가 그 뒤에 이어 붙으므로 보정한다.
    /// </summary>
    public static HttpClient CreateHttpClient(Uri loginServer, TimeSpan timeout)
    {
        var baseAddress = loginServer.AbsoluteUri.EndsWith('/') ? loginServer : new Uri(loginServer.AbsoluteUri + "/");
        var client = new HttpClient { BaseAddress = baseAddress, Timeout = timeout };
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue(ProtobufMediaType.Value));
        return client;
    }

    public Task<LoginApiResult<GuestLoginResponse>> GuestLoginAsync(GuestLoginRequest request, CancellationToken cancellationToken) =>
        PostAsync(LoginApiPaths.GuestLogin, request, GuestLoginResponse.Parser, cancellationToken);

    public Task<LoginApiResult<PasswordLoginResponse>> PasswordLoginAsync(
        PasswordLoginRequest request, CancellationToken cancellationToken) =>
        PostAsync(LoginApiPaths.PasswordLogin, request, PasswordLoginResponse.Parser, cancellationToken);

    /// <summary>로그인한 계정에 아이디/비밀번호를 연동한다. 인증이 필요한 요청이라 세션 토큰을 Bearer 헤더로 보낸다.</summary>
    public Task<LoginApiResult<LinkPasswordResponse>> LinkPasswordAsync(
        string sessionToken, LinkPasswordRequest request, CancellationToken cancellationToken) =>
        PostAsync(LoginApiPaths.LinkPassword, request, LinkPasswordResponse.Parser, cancellationToken, sessionToken);

    /// <param name="bearerToken">인증이 필요한 엔드포인트면 세션 토큰. 없으면 Authorization 헤더를 보내지 않는다.</param>
    public async Task<LoginApiResult<TResponse>> PostAsync<TResponse>(
        string path,
        IMessage request,
        MessageParser<TResponse> responseParser,
        CancellationToken cancellationToken,
        string? bearerToken = null)
        where TResponse : class, IMessage<TResponse>
    {
        using var content = new ByteArrayContent(request.ToByteArray());
        content.Headers.ContentType = new MediaTypeHeaderValue(ProtobufMediaType.Value);
        using var message = new HttpRequestMessage(HttpMethod.Post, path) { Content = content };
        if (bearerToken is not null)
        {
            // HttpClient.DefaultRequestHeaders에 두지 않고 요청마다 붙인다. 시나리오 모드는 HttpClient 하나를 여러 세션이 공유한다.
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        }

        using var response = await httpClient.SendAsync(message, cancellationToken);
        var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);

        if (response.IsSuccessStatusCode)
        {
            return LoginApiResult<TResponse>.Success(responseParser.ParseFrom(body));
        }

        return LoginApiResult<TResponse>.Fail(new LoginApiFailure(response.StatusCode, ReadErrorCode(response, body)));
    }

    private static ErrorCode ReadErrorCode(HttpResponseMessage response, byte[] body)
    {
        // 바디가 없거나(역직렬화 실패 400, 415, 413) 프록시가 만든 HTML 같은 다른 형식이면 에러 코드를 알 수 없다.
        if (body.Length == 0 || response.Content.Headers.ContentType?.MediaType != ProtobufMediaType.Value)
        {
            return ErrorCode.Unspecified;
        }

        try
        {
            return ErrorResponse.Parser.ParseFrom(body).Code;
        }
        catch (InvalidProtocolBufferException)
        {
            return ErrorCode.Unspecified;
        }
    }
}
