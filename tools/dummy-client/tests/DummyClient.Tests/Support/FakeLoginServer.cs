using System.Net;
using System.Net.Http.Headers;
using Google.Protobuf;
using MyGame.DummyClient.Network;
using MyGame.Protocol.Common.V1;
using MyGame.Protocol.Login.V1;

namespace MyGame.DummyClient.Tests.Support;

/// <summary>
/// 네트워크 없이 <see cref="HttpClient"/>에 끼우는 가짜 로그인 서버. 게스트 로그인(ADR 0003)과
/// 아이디/비밀번호 로그인·연동(ADR 0005) 규칙을 메모리로 흉내 낸다.
/// 실제 서버를 참조하지 않는 이유: 서비스 소스를 직접 참조하지 않고(AGENTS.md §2), 단위 테스트는 외부 의존 없이 돌아야 한다(§6.6).
/// </summary>
public sealed class FakeLoginServer : HttpMessageHandler
{
    public const string GatewayEndpoint = "localhost:7000";
    public static readonly Uri BaseAddress = new("http://login.test/");
    public static readonly DateTimeOffset SessionExpiresAt = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly Lock _lock = new();
    private readonly Dictionary<string, string> _guests = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _guestAccounts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Password, long AccountId)> _passwords = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _tokenAccounts = new(StringComparer.Ordinal);
    private readonly List<RecordedRequest> _requests = [];
    private long _nextAccountId = 1;

    public sealed record RecordedRequest(
        string Path,
        string? ContentType,
        GuestLoginRequest? GuestLogin,
        PasswordLoginRequest? PasswordLogin = null,
        string? Authorization = null);

    /// <summary>설정하면 다음 요청 한 번에 이 응답을 그대로 돌려준다.</summary>
    public Func<HttpResponseMessage>? NextResponse { get; set; }

    /// <summary>모든 요청을 처리하기 전에 실행한다. 요청 도중 취소·지연 같은 상황을 만들 때 쓴다.</summary>
    public Action? Intercept { get; set; }

    /// <summary>발급한 세션 토큰 전부. 출력에 토큰이 새는지 검사할 때 쓴다.</summary>
    public List<string> IssuedTokens { get; } = [];

    public IReadOnlyList<RecordedRequest> Requests
    {
        get
        {
            lock (_lock)
            {
                return [.. _requests];
            }
        }
    }

    public int GuestCount
    {
        get
        {
            lock (_lock)
            {
                return _guests.Count;
            }
        }
    }

    public HttpClient CreateClient() => new(this) { BaseAddress = BaseAddress };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Intercept?.Invoke();
        var path = request.RequestUri!.AbsolutePath.TrimStart('/');
        var contentType = request.Content?.Headers.ContentType?.MediaType;
        var body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);

        lock (_lock)
        {
            var isProtobuf = contentType == ProtobufMediaType.Value;
            var guestLogin = path == LoginApiPaths.GuestLogin && isProtobuf ? GuestLoginRequest.Parser.ParseFrom(body) : null;
            var passwordLogin = path == LoginApiPaths.PasswordLogin && isProtobuf ? PasswordLoginRequest.Parser.ParseFrom(body) : null;
            var authorization = request.Headers.Authorization?.ToString();
            _requests.Add(new RecordedRequest(path, contentType, guestLogin, passwordLogin, authorization));

            if (NextResponse is { } next)
            {
                NextResponse = null;
                return next();
            }

            if (path is not (LoginApiPaths.GuestLogin or LoginApiPaths.PasswordLogin or LoginApiPaths.LinkPassword))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            if (!isProtobuf)
            {
                return new HttpResponseMessage(HttpStatusCode.UnsupportedMediaType);
            }

            return path switch
            {
                LoginApiPaths.GuestLogin => HandleGuestLogin(guestLogin!),
                LoginApiPaths.PasswordLogin => HandlePasswordLogin(passwordLogin!),
                _ => HandleLinkPassword(request.Headers.Authorization, LinkPasswordRequest.Parser.ParseFrom(body)),
            };
        }
    }

    private HttpResponseMessage HandleGuestLogin(GuestLoginRequest request)
    {
        var hasId = request.GuestId.Length > 0;
        var hasSecret = request.GuestSecret.Length > 0;

        if (!hasId && !hasSecret)
        {
            if (!request.AgreeTerms)
            {
                return Error(HttpStatusCode.BadRequest, ErrorCode.TermsNotAgreed);
            }

            var guestId = $"guest-{_guests.Count + 1}";
            var guestSecret = $"secret-{Guid.NewGuid():N}";
            _guests[guestId] = guestSecret;
            _guestAccounts[guestId] = _nextAccountId++;
            return Ok(new GuestLoginResponse
            {
                SessionToken = IssueToken(_guestAccounts[guestId]),
                SessionExpiresAtUnixMs = SessionExpiresAt.ToUnixTimeMilliseconds(),
                GatewayEndpoint = GatewayEndpoint,
                GuestId = guestId,
                GuestSecret = guestSecret,
                IsNewAccount = true,
            });
        }

        if (!hasId || !hasSecret)
        {
            return Error(HttpStatusCode.BadRequest, ErrorCode.InvalidRequest);
        }

        if (!_guests.TryGetValue(request.GuestId, out var expected) || expected != request.GuestSecret)
        {
            return Error(HttpStatusCode.Unauthorized, ErrorCode.InvalidCredentials);
        }

        return Ok(new GuestLoginResponse
        {
            SessionToken = IssueToken(_guestAccounts[request.GuestId]),
            SessionExpiresAtUnixMs = SessionExpiresAt.ToUnixTimeMilliseconds(),
            GatewayEndpoint = GatewayEndpoint,
            GuestId = request.GuestId,
        });
    }

    /// <summary>발급한 세션 토큰이 가리키는 계정. 연동 뒤 같은 계정에 로그인했는지 확인할 때 쓴다.</summary>
    public long? AccountIdOf(string token)
    {
        lock (_lock)
        {
            return _tokenAccounts.TryGetValue(token, out var accountId) ? accountId : null;
        }
    }

    // 실제 서버의 정책(ADR 0005) 중 클라이언트 동작 확인에 필요한 만큼만 흉내 낸다: 없으면 생성, 있으면 비밀번호 비교.
    private HttpResponseMessage HandlePasswordLogin(PasswordLoginRequest request)
    {
        var username = request.Username.ToLowerInvariant();
        if (username.Length == 0)
        {
            return Error(HttpStatusCode.BadRequest, ErrorCode.InvalidUsername);
        }

        var isNew = false;
        if (!_passwords.TryGetValue(username, out var entry))
        {
            if (!request.AgreeTerms)
            {
                return Error(HttpStatusCode.BadRequest, ErrorCode.TermsNotAgreed);
            }

            entry = (request.Password, _nextAccountId++);
            _passwords[username] = entry;
            isNew = true;
        }
        else if (entry.Password != request.Password)
        {
            return Error(HttpStatusCode.Unauthorized, ErrorCode.InvalidCredentials);
        }

        return Ok(new PasswordLoginResponse
        {
            SessionToken = IssueToken(entry.AccountId),
            SessionExpiresAtUnixMs = SessionExpiresAt.ToUnixTimeMilliseconds(),
            GatewayEndpoint = GatewayEndpoint,
            IsNewAccount = isNew,
        });
    }

    private HttpResponseMessage HandleLinkPassword(AuthenticationHeaderValue? authorization, LinkPasswordRequest request)
    {
        if (authorization?.Scheme != "Bearer" || authorization.Parameter is null
            || !_tokenAccounts.TryGetValue(authorization.Parameter, out var accountId))
        {
            return Error(HttpStatusCode.Unauthorized, ErrorCode.Unauthenticated);
        }

        var username = request.Username.ToLowerInvariant();
        if (_passwords.TryGetValue(username, out var existing))
        {
            return existing.AccountId == accountId
                ? Error(HttpStatusCode.Conflict, ErrorCode.ProviderAlreadyLinked)
                : Error(HttpStatusCode.Conflict, ErrorCode.IdentityAlreadyLinked);
        }

        if (_passwords.Values.Any(p => p.AccountId == accountId))
        {
            return Error(HttpStatusCode.Conflict, ErrorCode.ProviderAlreadyLinked);
        }

        _passwords[username] = (request.Password, accountId);
        return Ok(new LinkPasswordResponse());
    }

    private string IssueToken(long accountId)
    {
        var token = $"token-{Guid.NewGuid():N}";
        IssuedTokens.Add(token);
        _tokenAccounts[token] = accountId;
        return token;
    }

    public static HttpResponseMessage Ok(IMessage message) => Protobuf(HttpStatusCode.OK, message);

    public static HttpResponseMessage Error(HttpStatusCode status, ErrorCode code) =>
        Protobuf(status, new ErrorResponse { Code = code });

    private static HttpResponseMessage Protobuf(HttpStatusCode status, IMessage message)
    {
        var content = new ByteArrayContent(message.ToByteArray());
        content.Headers.ContentType = new MediaTypeHeaderValue(ProtobufMediaType.Value);
        return new HttpResponseMessage(status) { Content = content };
    }
}
