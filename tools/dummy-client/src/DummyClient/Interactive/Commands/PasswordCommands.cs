using MyGame.DummyClient.Session;
using MyGame.Protocol.Common.V1;

namespace MyGame.DummyClient.Interactive.Commands;

/// <summary>
/// <c>login password &lt;아이디&gt;</c>: 아이디/비밀번호 로그인. 서버에 이 아이디의 계정이 없으면 새 계정을 만들어 로그인한다(ADR 0005).
/// 비밀번호는 인자로 받지 않고 프롬프트로 입력받는다.
/// </summary>
public sealed class LoginPasswordCommand : ICommand
{
    private const string NoTermsFlag = "--no-terms";
    private const string MarketingFlag = "--marketing";

    private static readonly string[] _allowedFlags = [NoTermsFlag, MarketingFlag];

    public string Name => "login password";

    public string Usage => $"<아이디> [{NoTermsFlag}] [{MarketingFlag}]";

    public string Description =>
        "아이디/비밀번호 로그인. 아이디에 연결된 계정이 없으면 새 계정을 만든다. 비밀번호는 입력 프롬프트로 받는다. "
        + $"{NoTermsFlag}: 약관 미동의로 요청, {MarketingFlag}: 마케팅 수신 동의 (둘 다 새 계정을 만들 때만 적용)";

    public async Task ExecuteAsync(CommandContext context, IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        if (!UsernameArgument.TryParse(args, _allowedFlags, out var username, out var flags, out var error))
        {
            await context.Output.WriteLineAsync($"{error}\n사용법: {Name} {Usage}");
            return;
        }

        var password = await context.SecretPrompt.ReadSecretAsync("비밀번호: ", cancellationToken);
        if (password is null)
        {
            await context.Output.WriteLineAsync("비밀번호를 입력받지 못해 취소했습니다.");
            return;
        }

        var options = new PasswordLoginOptions(AgreeTerms: !flags.Has(NoTermsFlag), AgreeMarketing: flags.Has(MarketingFlag));
        var outcome = await context.Session.LoginWithPasswordAsync(username, password, options, cancellationToken);
        await LoginOutput.WriteAsync(context.Output, outcome);

        var hint = outcome.Failure?.ErrorCode switch
        {
            ErrorCode.TermsNotAgreed => $"  이 아이디의 계정이 없어 새로 만들려면 약관 동의가 필요합니다({NoTermsFlag} 없이 다시 실행).",
            ErrorCode.IdentityLocked => "  비밀번호를 연속으로 틀려 이 아이디가 잠시 잠겼습니다. 잠금이 풀린 뒤 다시 시도하세요(local 기본 15분).",
            _ => null,
        };
        if (hint is not null)
        {
            await context.Output.WriteLineAsync(hint);
        }
    }
}

/// <summary><c>link password &lt;아이디&gt;</c>: 로그인한 계정에 아이디/비밀번호 로그인 수단을 추가한다(ADR 0003).</summary>
public sealed class LinkPasswordCommand : ICommand
{
    public string Name => "link password";

    public string Usage => "<아이디>";

    public string Description => "로그인한 계정에 아이디/비밀번호를 연동. 이후 그 아이디로 로그인하면 같은 계정에 들어간다.";

    public async Task ExecuteAsync(CommandContext context, IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        if (!UsernameArgument.TryParse(args, [], out var username, out _, out var error))
        {
            await context.Output.WriteLineAsync($"{error}\n사용법: {Name} {Usage}");
            return;
        }

        if (!context.Session.IsLoggedIn)
        {
            // 서버에 보내도 401일 뿐이므로 먼저 알려 준다.
            await WriteNotLoggedInAsync(context);
            return;
        }

        var password = await context.SecretPrompt.ReadSecretAsync("연동할 비밀번호: ", cancellationToken);
        if (password is null)
        {
            await context.Output.WriteLineAsync("비밀번호를 입력받지 못해 취소했습니다.");
            return;
        }

        // 비밀번호를 입력하는 동안 세션이 만료될 수 있다. 그대로 부르면 LinkPasswordAsync가 예외를 던져 셸이 종료되므로 다시 확인한다.
        // 이 확인과 LinkPasswordAsync 안의 확인 사이에는 await가 없어 그 틈에 만료 판정이 바뀌지 않는다.
        if (!context.Session.IsLoggedIn)
        {
            await WriteNotLoggedInAsync(context);
            return;
        }

        var failure = await context.Session.LinkPasswordAsync(username, password, cancellationToken);
        if (failure is null)
        {
            await context.Output.WriteLineAsync($"연동 성공: 이제 'login password {username}'으로 이 계정에 로그인할 수 있습니다.");
            return;
        }

        await context.Output.WriteLineAsync($"연동 실패: {failure}");
        var hint = failure.ErrorCode switch
        {
            ErrorCode.IdentityAlreadyLinked => "  이 아이디는 이미 다른 계정에 연결되어 있습니다. 그 계정으로 로그인하려면 'login password'를 쓰세요.",
            ErrorCode.ProviderAlreadyLinked => "  이 계정에는 이미 아이디/비밀번호가 연동되어 있습니다.",
            _ => null,
        };
        if (hint is not null)
        {
            await context.Output.WriteLineAsync(hint);
        }
    }

    private static Task WriteNotLoggedInAsync(CommandContext context) =>
        context.Output.WriteLineAsync("로그인하지 않았거나 세션이 만료됐습니다. 먼저 로그인하세요(예: login guest).");
}

/// <summary>첫 인자는 아이디, 나머지는 허용된 플래그인 명령의 인자 해석.</summary>
internal static class UsernameArgument
{
    private const string FlagPrefix = "--";

    public static bool TryParse(
        IReadOnlyList<string> args,
        IReadOnlyCollection<string> allowedFlags,
        out string username,
        out CommandFlags flags,
        out string? error)
    {
        username = "";
        if (args.Count == 0 || args[0].StartsWith(FlagPrefix, StringComparison.Ordinal))
        {
            CommandFlags.TryParse([], allowedFlags, out flags, out _);
            error = "아이디를 입력하세요.";
            return false;
        }

        username = args[0];
        return CommandFlags.TryParse(args.Skip(1).ToArray(), allowedFlags, out flags, out error);
    }
}
