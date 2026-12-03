using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;
using MyGame.LoginServer.Accounts;
using MyGame.LoginServer.Auth;
using MyGame.LoginServer.Endpoints;
using MyGame.LoginServer.Http;
using MyGame.LoginServer.Options;
using MyGame.LoginServer.Security;
using MyGame.LoginServer.Sessions;
using Npgsql;
using IPNetwork = System.Net.IPNetwork;

var builder = WebApplication.CreateBuilder(args);

// 서비스 설정은 config/<환경>/login-server.json 에 둔다(AGENTS.md §2). 경로는 환경 변수로 받으며 없으면 시작하지 않는다.
const string ConfigFileKey = "LOGIN_SERVER_CONFIG_FILE";
var configFile = builder.Configuration[ConfigFileKey];
if (string.IsNullOrWhiteSpace(configFile))
{
    throw new InvalidOperationException($"필수 환경 변수 {ConfigFileKey} 가 설정되지 않았습니다.");
}
builder.Configuration.AddJsonFile(Path.GetFullPath(configFile), optional: false, reloadOnChange: false);
// 설정 파일보다 환경 변수·명령줄 인자가 우선하도록 다시 추가한다.
builder.Configuration.AddEnvironmentVariables();
builder.Configuration.AddCommandLine(args);

builder.Services.AddOptions<RequestLimitsOptions>()
    .BindConfiguration(RequestLimitsOptions.SectionName)
    .Validate(o => o.MaxBodyBytes > 0, $"{RequestLimitsOptions.SectionName}:{nameof(RequestLimitsOptions.MaxBodyBytes)} 는 0 보다 커야 합니다.")
    .ValidateOnStart();
builder.Services.AddOptions<DebugEndpointsOptions>()
    .BindConfiguration(DebugEndpointsOptions.SectionName);
// 연결 문자열은 비밀이므로 환경 변수로만 받는다. 없으면 기본값으로 대체하지 않고 시작을 실패시킨다(AGENTS.md §7.1).
builder.Services.AddOptions<ConnectionStringsOptions>()
    .BindConfiguration(ConnectionStringsOptions.SectionName)
    .Validate(o => !string.IsNullOrWhiteSpace(o.Postgres), "환경 변수 ConnectionStrings__Postgres 가 설정되지 않았습니다.")
    .Validate(o => !string.IsNullOrWhiteSpace(o.Valkey), "환경 변수 ConnectionStrings__Valkey 가 설정되지 않았습니다.")
    .ValidateOnStart();
builder.Services.AddOptions<SessionTokenOptions>()
    .BindConfiguration(SessionTokenOptions.SectionName)
    .Validate(o => o.TtlSeconds > 0, $"{SessionTokenOptions.SectionName}:{nameof(SessionTokenOptions.TtlSeconds)} 는 0 보다 커야 합니다.")
    .ValidateOnStart();
builder.Services.AddOptions<GatewayOptions>()
    .BindConfiguration(GatewayOptions.SectionName)
    .Validate(o => !string.IsNullOrWhiteSpace(o.PublicEndpoint), $"{GatewayOptions.SectionName}:{nameof(GatewayOptions.PublicEndpoint)} 가 설정되지 않았습니다.")
    .ValidateOnStart();
builder.Services.AddOptions<LoginRateLimitOptions>()
    .BindConfiguration(LoginRateLimitOptions.SectionName)
    .Validate(o => o.PermitLimit > 0 && o.WindowSeconds > 0, $"{LoginRateLimitOptions.SectionName} 의 PermitLimit, WindowSeconds 는 0 보다 커야 합니다.")
    .ValidateOnStart();
builder.Services.AddOptions<PasswordLoginOptions>()
    .BindConfiguration(PasswordLoginOptions.SectionName)
    .Validate(o => o.MaxFailedAttempts > 0 && o.LockoutSeconds > 0, $"{PasswordLoginOptions.SectionName} 의 MaxFailedAttempts, LockoutSeconds 는 0 보다 커야 합니다.")
    .ValidateOnStart();
builder.Services.AddOptions<PasswordHashingOptions>()
    .BindConfiguration(PasswordHashingOptions.SectionName)
    .Validate(o => o.MaxConcurrency > 0 && o.MaxQueueWaitMilliseconds > 0, $"{PasswordHashingOptions.SectionName} 의 MaxConcurrency, MaxQueueWaitMilliseconds 는 0 보다 커야 합니다.")
    .ValidateOnStart();

// NpgsqlDataSource는 커넥션 풀을 가진 앱 전체 공용 객체다. 만들 때는 접속하지 않고 첫 쿼리 때 연결한다.
builder.Services.AddSingleton(sp =>
    NpgsqlDataSource.Create(sp.GetRequiredService<IOptions<ConnectionStringsOptions>>().Value.Postgres));
builder.Services.AddSingleton<ValkeyConnection>();
builder.Services.AddSingleton<IAccountRepository, PostgresAccountRepository>();
builder.Services.AddSingleton<ISessionStore, ValkeySessionStore>();
builder.Services.AddSingleton<IPasswordHasher, Argon2PasswordHasher>();
builder.Services.AddSingleton<LoginFinalizer>();
builder.Services.AddSingleton<GuestLoginService>();
builder.Services.AddSingleton<PasswordLoginService>();
builder.Services.AddSingleton<LinkPasswordService>();
builder.Services.AddLoginRateLimiter();
builder.Services.AddSessionAuthentication();

builder.Services.AddOptions<ProxyForwardingOptions>()
    .BindConfiguration(ProxyForwardingOptions.SectionName)
    .Validate(
        o => !o.Enabled || (o.KnownNetworks.Length > 0 && o.KnownNetworks.All(n => IPNetwork.TryParse(n, out _))),
        $"{ProxyForwardingOptions.SectionName}:Enabled 이면 KnownNetworks 에 올바른 CIDR 을 하나 이상 지정해야 합니다.")
    .Validate(o => o.ForwardLimit >= 1, $"{ProxyForwardingOptions.SectionName}:ForwardLimit 는 1 이상이어야 합니다.")
    .ValidateOnStart();
builder.Services.AddOptions<ForwardedHeadersOptions>()
    .Configure<IOptions<ProxyForwardingOptions>>((options, settings) =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
        options.ForwardLimit = settings.Value.ForwardLimit;
        // 기본값(루프백만 신뢰)을 비우고 설정한 프록시 네트워크만 신뢰한다.
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        foreach (var network in settings.Value.KnownNetworks)
        {
            options.KnownIPNetworks.Add(IPNetwork.Parse(network));
        }
    });

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHealthChecks();
// 바디 역직렬화 실패 등 바인딩 오류는 개발 환경에서도 예외 페이지(500)가 아닌 400 으로 응답한다.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);

var app = builder.Build();

// 레이트 리밋이 실제 클라이언트 IP를 보도록 가장 먼저 복원한다.
if (app.Services.GetRequiredService<IOptions<ProxyForwardingOptions>>().Value.Enabled)
{
    app.UseForwardedHeaders();
}

app.UseMiddleware<RequestBodyLimitMiddleware>();
app.UseRateLimiter();
// 레이트 리밋 뒤에 둬서, 리밋을 넘긴 요청은 세션 조회(Valkey)까지 가지 않게 한다.
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/healthz");
app.MapAuthEndpoints();

if (app.Services.GetRequiredService<IOptions<DebugEndpointsOptions>>().Value.Enabled)
{
    app.MapDebugEndpoints();
}

app.Run();

// WebApplicationFactory<Program> 에서 참조하기 위해 공개한다.
public partial class Program;
