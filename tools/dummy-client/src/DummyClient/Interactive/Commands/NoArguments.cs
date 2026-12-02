namespace MyGame.DummyClient.Interactive.Commands;

/// <summary>
/// 인자를 받지 않는 명령의 공용 검사. 오타 난 인자를 조용히 무시하면 <c>guest forget --dry-run</c>처럼
/// 사용자가 기대한 것과 다른 동작(실제 삭제)이 일어나므로, 인자가 있으면 실행하지 않고 오류를 보여 준다.
/// </summary>
internal static class NoArguments
{
    /// <returns>인자가 없어 명령을 실행해도 되면 true.</returns>
    public static async Task<bool> EnsureAsync(CommandContext context, ICommand command, IReadOnlyList<string> args)
    {
        if (CommandFlags.TryParse(args, [], out _, out var error))
        {
            return true;
        }

        await context.Output.WriteLineAsync($"{error}\n사용법: {command.Name} (인자 없음)");
        return false;
    }
}
