namespace MyGame.DummyClient.Interactive.Commands;

/// <summary><c>guest show</c>: 현재 프로필에 저장된 게스트 ID를 보여 준다. 비밀값은 출력하지 않는다.</summary>
public sealed class GuestShowCommand : ICommand
{
    public string Name => "guest show";

    public string Usage => "";

    public string Description => "현재 프로필에 저장된 게스트 ID 표시";

    public async Task ExecuteAsync(CommandContext context, IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        if (!await NoArguments.EnsureAsync(context, this, args))
        {
            return;
        }

        var stored = await context.Session.FindStoredGuestAsync(cancellationToken);
        await context.Output.WriteLineAsync(stored is null
            ? $"프로필 '{context.Session.Profile}'에 저장된 게스트가 없습니다."
            : $"게스트 ID: {stored.GuestId}");
    }
}

/// <summary>
/// <c>guest forget</c>: 저장된 게스트 자격 증명을 지운다. 서버 계정은 그대로 남지만, 비밀값이 없어지므로 다시 로그인할 수 없다.
/// </summary>
public sealed class GuestForgetCommand : ICommand
{
    public string Name => "guest forget";

    public string Usage => "";

    public string Description => "현재 프로필에 저장된 게스트 자격 증명 삭제 (이 게스트로는 다시 로그인할 수 없게 됨)";

    public async Task ExecuteAsync(CommandContext context, IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        if (!await NoArguments.EnsureAsync(context, this, args))
        {
            return;
        }

        var removed = await context.Session.ForgetStoredGuestAsync(cancellationToken);
        await context.Output.WriteLineAsync(removed
            ? $"프로필 '{context.Session.Profile}'의 게스트 자격 증명을 지웠습니다."
            : $"프로필 '{context.Session.Profile}'에 저장된 게스트가 없습니다.");
    }
}
