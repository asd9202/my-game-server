using Microsoft.Extensions.Options;
using MyGame.LoginServer.Accounts;
using MyGame.LoginServer.Auth;
using MyGame.LoginServer.Endpoints;
using MyGame.LoginServer.Http;
using MyGame.LoginServer.Options;
using MyGame.LoginServer.Sessions;
using Npgsql;
using StackExchange.Redis;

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

// NpgsqlDataSource는 커넥션 풀을 가진 앱 전체 공용 객체다. 만들 때는 접속하지 않고 첫 쿼리 때 연결한다.
builder.Services.AddSingleton(sp =>
    NpgsqlDataSource.Create(sp.GetRequiredService<IOptions<ConnectionStringsOptions>>().Value.Postgres));
// ConnectionMultiplexer도 앱 전체에서 하나를 공유한다(내부에서 명령을 다중화하므로 요청마다 만들지 않는다).
// AbortOnConnectFail=false: Valkey가 잠시 내려가 있어도 예외 대신 백그라운드에서 재연결을 시도한다.
builder.Services.AddSingleton<IConnectionMultiplexer>(sp =>
{
    var configuration = ConfigurationOptions.Parse(
        sp.GetRequiredService<IOptions<ConnectionStringsOptions>>().Value.Valkey);
    configuration.AbortOnConnectFail = false;
    return ConnectionMultiplexer.Connect(configuration);
});
builder.Services.AddSingleton<IAccountRepository, PostgresAccountRepository>();
builder.Services.AddSingleton<ISessionStore, ValkeySessionStore>();
builder.Services.AddSingleton<GuestLoginService>();
builder.Services.AddLoginRateLimiter();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHealthChecks();
// 바디 역직렬화 실패 등 바인딩 오류는 개발 환경에서도 예외 페이지(500)가 아닌 400 으로 응답한다.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);

var app = builder.Build();

app.UseMiddleware<RequestBodyLimitMiddleware>();
app.UseRateLimiter();

app.MapHealthChecks("/healthz");
app.MapAuthEndpoints();

if (app.Services.GetRequiredService<IOptions<DebugEndpointsOptions>>().Value.Enabled)
{
    app.MapDebugEndpoints();
}

app.Run();

// WebApplicationFactory<Program> 에서 참조하기 위해 공개한다.
public partial class Program;
