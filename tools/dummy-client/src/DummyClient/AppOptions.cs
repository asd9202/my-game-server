using System.Globalization;

namespace MyGame.DummyClient;

/// <summary>
/// 명령줄 옵션. 값이 몇 개 안 되어 별도 파서 패키지 없이 직접 해석한다.
/// </summary>
public sealed record AppOptions
{
    // 로컬 로그인 서버(config/local/login-server.json의 Urls)와 같은 루프백 주소. dev 등 다른 서버는 --login-url로 지정한다.
    public static readonly Uri DefaultLoginUrl = new("http://localhost:5080/");
    public const string DefaultProfile = "default";
    public const int DefaultTimeoutSeconds = 10;

    // HttpClient.Timeout은 약 24.8일(int.MaxValue 밀리초)을 넘으면 예외를 던진다. 더미 테스트에 그렇게 긴 값은 필요 없으므로 1시간으로 막는다.
    public const int MaxTimeoutSeconds = 3600;

    public const string Usage = """
        사용법: DummyClient [옵션]

        옵션 없이 실행하면 대화형 모드로 시작합니다. --scenario를 주면 시나리오 모드로 실행하고 결과를 요약한 뒤 끝납니다.

          --login-url <url>          로그인 서버 주소 (기본: http://localhost:5080)
          --profile <이름>            대화형 모드 프로필. 프로필마다 게스트를 따로 저장 (기본: default)
          --credentials-file <경로>   게스트 자격 증명 파일 (기본: ~/.mygame/dummy-client/guest-credentials.json)
          --timeout-seconds <초>      HTTP 요청 타임아웃 (기본: 10, 최대: 3600)
          --scenario <이름>           시나리오 모드로 실행
          --count <n>                시나리오 봇 수 (기본: 1)
          --concurrency <n>          동시에 실행할 봇 수 (기본: 1)
          --list-scenarios           시나리오 목록 출력
          -h, --help                 이 도움말
        """;

    public Uri LoginUrl { get; init; } = DefaultLoginUrl;

    public string Profile { get; init; } = DefaultProfile;

    public string? CredentialsFile { get; init; }

    public int TimeoutSeconds { get; init; } = DefaultTimeoutSeconds;

    public string? Scenario { get; init; }

    public int Count { get; init; } = 1;

    public int Concurrency { get; init; } = 1;

    public bool ListScenarios { get; init; }

    public bool ShowHelp { get; init; }

    public static bool TryParse(IReadOnlyList<string> args, out AppOptions options, out string? error)
    {
        options = new AppOptions();
        error = null;

        for (var i = 0; i < args.Count; i++)
        {
            var name = args[i];
            switch (name)
            {
                case "-h" or "--help":
                    options = options with { ShowHelp = true };
                    continue;
                case "--list-scenarios":
                    options = options with { ListScenarios = true };
                    continue;
            }

            if (i + 1 >= args.Count)
            {
                error = $"{name} 옵션에 값이 없습니다.";
                return false;
            }

            var value = args[++i];
            switch (name)
            {
                case "--login-url":
                    if (!Uri.TryCreate(value, UriKind.Absolute, out var url) || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
                    {
                        error = $"--login-url 은 http(s) 절대 주소여야 합니다: {value}";
                        return false;
                    }

                    options = options with { LoginUrl = url };
                    break;
                case "--profile":
                    options = options with { Profile = value };
                    break;
                case "--credentials-file":
                    options = options with { CredentialsFile = value };
                    break;
                case "--scenario":
                    options = options with { Scenario = value };
                    break;
                case "--timeout-seconds":
                    if (!TryParsePositive(name, value, out var timeout, out error))
                    {
                        return false;
                    }

                    if (timeout > MaxTimeoutSeconds)
                    {
                        error = $"{name} 은 {MaxTimeoutSeconds} 이하여야 합니다: {value}";
                        return false;
                    }

                    options = options with { TimeoutSeconds = timeout };
                    break;
                case "--count":
                    if (!TryParsePositive(name, value, out var count, out error))
                    {
                        return false;
                    }

                    options = options with { Count = count };
                    break;
                case "--concurrency":
                    if (!TryParsePositive(name, value, out var concurrency, out error))
                    {
                        return false;
                    }

                    options = options with { Concurrency = concurrency };
                    break;
                default:
                    error = $"알 수 없는 옵션: {name}";
                    return false;
            }
        }

        return true;
    }

    private static bool TryParsePositive(string name, string value, out int result, out string? error)
    {
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result) && result > 0)
        {
            error = null;
            return true;
        }

        error = $"{name} 은 1 이상의 정수여야 합니다: {value}";
        return false;
    }
}
