using System.Diagnostics.CodeAnalysis;
using MyGame.DummyClient.Interactive.Commands;

namespace MyGame.DummyClient.Interactive;

/// <summary>
/// 입력 토큰을 명령에 연결한다. 이름이 여러 단어인 명령(<c>login guest</c>)이 있으므로 가장 길게 일치하는 이름을 고른다.
/// </summary>
public sealed class CommandRegistry
{
    private readonly List<(string[] Words, ICommand Command)> _commands = [];

    public IEnumerable<ICommand> Commands => _commands.Select(c => c.Command);

    /// <summary>대화형 모드의 기본 명령 목록. 새 명령은 여기에 추가한다.</summary>
    public static CommandRegistry CreateDefault()
    {
        var registry = new CommandRegistry();
        registry.Register(new HelpCommand(registry));
        registry.Register(new StatusCommand());
        registry.Register(new LoginGuestCommand());
        registry.Register(new LoginPasswordCommand());
        registry.Register(new LinkPasswordCommand());
        registry.Register(new GuestShowCommand());
        registry.Register(new GuestForgetCommand());
        registry.Register(new LogoutCommand());
        return registry;
    }

    public void Register(ICommand command)
    {
        var words = command.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (_commands.Any(c => c.Words.SequenceEqual(words, StringComparer.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"이미 등록된 명령입니다: {command.Name}");
        }

        _commands.Add((words, command));
    }

    /// <summary>
    /// <paramref name="tokens"/> 앞부분과 이름이 일치하는 명령을 찾는다. 찾으면 나머지 토큰을 <paramref name="args"/>로 준다.
    /// </summary>
    public bool TryResolve(IReadOnlyList<string> tokens, [NotNullWhen(true)] out ICommand? command, out IReadOnlyList<string> args)
    {
        var match = _commands
            .Where(c => c.Words.Length <= tokens.Count
                && c.Words.Select((word, i) => string.Equals(word, tokens[i], StringComparison.OrdinalIgnoreCase)).All(same => same))
            .OrderByDescending(c => c.Words.Length)
            .FirstOrDefault();

        if (match.Command is null)
        {
            command = null;
            args = [];
            return false;
        }

        command = match.Command;
        args = tokens.Skip(match.Words.Length).ToArray();
        return true;
    }
}
