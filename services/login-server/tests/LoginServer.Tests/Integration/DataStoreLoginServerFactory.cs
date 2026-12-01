using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using MyGame.LoginServer.Options;
using MyGame.LoginServer.Tests.Support;
using Npgsql;
using StackExchange.Redis;
using Testcontainers.PostgreSql;

namespace MyGame.LoginServer.Tests.Integration;

/// <summary>
/// Testcontainers로 PostgreSQL·Valkey 컨테이너를 띄우고 마이그레이션을 적용한 뒤 서버를 연결하는 팩토리.
/// 로컬 개발용 Compose 데이터와 섞이지 않도록 테스트 클래스마다 새 컨테이너를 쓰고 끝나면 지운다.
/// 실행하려면 Docker가 켜져 있어야 한다.
/// </summary>
public sealed class DataStoreLoginServerFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    // 로컬 Compose(ADR 0002)와 같은 이미지를 쓴다.
    private const string PostgresImage = "postgres:19";
    private const string ValkeyImage = "valkey/valkey:9.2";
    private const int ValkeyPort = 6379;
    // 테스트 컨테이너 전용 가짜 비밀번호 (AGENTS.md §7.1 허용 예외).
    private const string ValkeyPassword = "test-secret-do-not-use";

    /// <summary>
    /// 테스트가 기대하는 세션 TTL. config/local 값에 기대지 않고 여기서 지정해, 설정 파일이 바뀌어도
    /// 테스트가 "설정한 TTL이 그대로 적용되는지"를 정확히 검증하게 한다. 로컬 기본값(3600)과 다르게 둔다.
    /// </summary>
    public const int SessionTtlSeconds = 900;

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder(PostgresImage).Build();

    private readonly IContainer _valkey = new ContainerBuilder(ValkeyImage)
        .WithPortBinding(ValkeyPort, assignRandomHostPort: true)
        .WithCommand("valkey-server", "--requirepass", ValkeyPassword)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Ready to accept connections"))
        .Build();

    static DataStoreLoginServerFactory() => TestRepository.UseLocalLoginServerConfig();

    public string PostgresConnectionString => _postgres.GetConnectionString();

    public string ValkeyConnectionString =>
        $"{_valkey.Hostname}:{_valkey.GetMappedPublicPort(ValkeyPort)},password={ValkeyPassword}";

    public async ValueTask InitializeAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await Task.WhenAll(_postgres.StartAsync(cancellationToken), _valkey.StartAsync(cancellationToken));
        await ApplyMigrationsAsync(cancellationToken);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
        await _valkey.DisposeAsync();
    }

    public async Task<ConnectionMultiplexer> ConnectValkeyAsync() =>
        await ConnectionMultiplexer.ConnectAsync(ValkeyConnectionString);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting($"{ConnectionStringsOptions.SectionName}:{nameof(ConnectionStringsOptions.Postgres)}", PostgresConnectionString);
        builder.UseSetting($"{ConnectionStringsOptions.SectionName}:{nameof(ConnectionStringsOptions.Valkey)}", ValkeyConnectionString);
        builder.UseSetting($"{SessionTokenOptions.SectionName}:{nameof(SessionTokenOptions.TtlSeconds)}", SessionTtlSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        // 레이트 리밋은 GuestLoginEndpointTests에서 따로 검증한다. 여기서는 테스트가 리밋에 걸리지 않게 넉넉히 둔다.
        builder.UseSetting($"{LoginRateLimitOptions.SectionName}:{nameof(LoginRateLimitOptions.PermitLimit)}", "10000");
    }

    // 마이그레이션 도구는 아직 미정(AGENTS.md §0)이므로, 파일명(V0001__...) 순서대로 SQL을 그대로 실행한다.
    private async Task ApplyMigrationsAsync(CancellationToken cancellationToken)
    {
        var directory = Path.Combine(TestRepository.Root, "deploy", "db", "migrations");
        var files = Directory.GetFiles(directory, "V*.sql").Order(StringComparer.Ordinal);

        await using var connection = new NpgsqlConnection(PostgresConnectionString);
        await connection.OpenAsync(cancellationToken);
        foreach (var file in files)
        {
            await using var command = new NpgsqlCommand(await File.ReadAllTextAsync(file, cancellationToken), connection);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }
}
