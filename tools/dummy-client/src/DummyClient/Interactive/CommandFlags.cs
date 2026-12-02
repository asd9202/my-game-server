namespace MyGame.DummyClient.Interactive;

/// <summary>
/// <c>--name</c> 형태의 불리언 플래그만 받는 명령 인자 해석기. 오타 난 플래그를 조용히 무시하면
/// 사용자가 의도와 다른 요청을 보내게 되므로 모르는 인자는 오류로 돌려준다.
/// </summary>
public sealed class CommandFlags
{
    private readonly HashSet<string> _present;

    private CommandFlags(HashSet<string> present) => _present = present;

    public bool Has(string flag) => _present.Contains(flag);

    public static bool TryParse(
        IReadOnlyList<string> args, IReadOnlyCollection<string> allowed, out CommandFlags flags, out string? error)
    {
        var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (var arg in args)
        {
            if (!allowed.Contains(arg))
            {
                flags = new CommandFlags(present);
                error = $"알 수 없는 인자: {arg}";
                return false;
            }

            present.Add(arg);
        }

        flags = new CommandFlags(present);
        error = null;
        return true;
    }
}
