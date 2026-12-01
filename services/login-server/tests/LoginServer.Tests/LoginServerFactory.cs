using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using MyGame.LoginServer.Tests.Support;

namespace MyGame.LoginServer.Tests;

/// <summary>
/// 저장소의 config/local/login-server.json 을 읽어 서버를 띄우는 테스트용 팩토리. DB·Valkey 없이 동작한다.
/// 저장소에 실제로 접속하는 테스트는 <see cref="Integration.DataStoreLoginServerFactory"/>를 쓴다.
/// </summary>
public sealed class LoginServerFactory : WebApplicationFactory<Program>
{
    static LoginServerFactory() => TestRepository.UseLocalLoginServerConfig();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // 연결 문자열은 필수 설정이라 비워 둘 수 없다. 접속하지 않는 테스트용으로 닿지 않는 주소(포트 1)를 넣는다.
        // 두 클라이언트 모두 실제 쿼리를 보낼 때 접속하므로 저장소를 쓰지 않는 엔드포인트는 그대로 동작한다.
        builder.UseSetting("ConnectionStrings:Postgres", "Host=127.0.0.1;Port=1;Username=unused;Password=test-secret-do-not-use;Database=unused");
        builder.UseSetting("ConnectionStrings:Valkey", "127.0.0.1:1,abortConnect=false");
    }
}
