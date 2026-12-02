namespace MyGame.DummyClient.Interactive.Commands;

/// <summary><c>help</c>: 등록된 명령 목록.</summary>
public sealed class HelpCommand(CommandRegistry registry) : ICommand
{
    public string Name => "help";

    public string Usage => "";

    public string Description => "명령 목록";

    public async Task ExecuteAsync(CommandContext context, IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        if (!await NoArguments.EnsureAsync(context, this, args))
        {
            return;
        }

        foreach (var command in registry.Commands)
        {
            var signature = command.Usage.Length == 0 ? command.Name : $"{command.Name} {command.Usage}";
            await context.Output.WriteLineAsync($"  {signature}");
            await context.Output.WriteLineAsync($"      {command.Description}");
        }

        await context.Output.WriteLineAsync("  exit | quit");
        await context.Output.WriteLineAsync("      종료");
    }
}

/// <summary><c>status</c>: 현재 프로필의 로그인 상태.</summary>
public sealed class StatusCommand : ICommand
{
    public string Name => "status";

    public string Usage => "";

    public string Description => "현재 로그인 상태";

    public async Task ExecuteAsync(CommandContext context, IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        if (!await NoArguments.EnsureAsync(context, this, args))
        {
            return;
        }

        var session = context.Session;
        await context.Output.WriteLineAsync($"프로필: {session.Profile}");

        if (session.Auth is null)
        {
            await context.Output.WriteLineAsync("로그인하지 않음");
            return;
        }

        await context.Output.WriteLineAsync(session.IsLoggedIn
            ? $"로그인됨 ({session.Auth.Method})"
            : $"세션 만료됨 ({session.Auth.Method}) — 다시 로그인하세요");
        await LoginOutput.WriteSessionAsync(context.Output, session.Auth);
    }
}

/// <summary><c>logout</c>: 로컬 세션을 버린다.</summary>
public sealed class LogoutCommand : ICommand
{
    public string Name => "logout";

    public string Usage => "";

    public string Description => "로컬 세션 버리기 (서버 세션은 TTL로 만료, 저장된 게스트는 유지)";

    public async Task ExecuteAsync(CommandContext context, IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        if (!await NoArguments.EnsureAsync(context, this, args))
        {
            return;
        }

        context.Session.Logout();
        await context.Output.WriteLineAsync("로그아웃했습니다.");
    }
}
