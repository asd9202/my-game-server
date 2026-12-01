namespace MyGame.LoginServer.Tests.Support;

/// <summary>테스트가 저장소 안의 파일(config, 마이그레이션)을 찾을 수 있게 저장소 루트를 계산한다.</summary>
internal static class TestRepository
{
    private const string SolutionFileName = "MyGameServer.slnx";

    public static string Root { get; } = FindRoot();

    /// <summary>
    /// 서버는 LOGIN_SERVER_CONFIG_FILE 이 없으면 시작하지 않으므로 호스트 생성 전에 저장소의 local 설정을 가리키게 한다.
    /// </summary>
    public static void UseLocalLoginServerConfig() =>
        Environment.SetEnvironmentVariable(
            "LOGIN_SERVER_CONFIG_FILE", Path.Combine(Root, "config", "local", "login-server.json"));

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, SolutionFileName)))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException($"{SolutionFileName} 를 찾을 수 없습니다: {AppContext.BaseDirectory}");
    }
}
