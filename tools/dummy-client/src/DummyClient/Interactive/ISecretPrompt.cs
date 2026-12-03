namespace MyGame.DummyClient.Interactive;

/// <summary>
/// 비밀번호처럼 화면에 남기면 안 되는 값을 입력받는다(AGENTS.md §4.3). 명령 인자로 받으면 셸 기록·화면에 그대로 남기 때문에
/// 프롬프트로 따로 받는다. 입력이 끝났으면(EOF) null.
/// </summary>
public interface ISecretPrompt
{
    Task<string?> ReadSecretAsync(string prompt, CancellationToken cancellationToken);
}

/// <summary>
/// 콘솔용 구현. 터미널에서 직접 입력하면 키를 화면에 표시하지 않고 읽는다.
/// 입력이 파이프·파일로 들어오면(스크립트 실행) 셸 입력의 다음 줄을 비밀번호로 읽는다.
/// </summary>
public sealed class ConsoleSecretPrompt(TextWriter output) : ISecretPrompt
{
    // 사람이 느끼지 못할 만큼 짧고, CPU를 거의 쓰지 않을 만큼은 긴 간격.
    private static readonly TimeSpan _keyPollInterval = TimeSpan.FromMilliseconds(50);

    public async Task<string?> ReadSecretAsync(string prompt, CancellationToken cancellationToken)
    {
        await output.WriteAsync(prompt);
        if (Console.IsInputRedirected)
        {
            return await Console.In.ReadLineAsync(cancellationToken);
        }

        // ReadKey(intercept: true)는 누른 키를 화면에 출력하지 않는다. 다만 ReadKey는 취소할 수 없는 블로킹 호출이라,
        // 키가 들어오기 전에 바로 부르면 Ctrl+C로 명령을 취소해도 계속 키를 기다리다가 셸에서 입력한 다음 명령의 첫 글자를
        // 가로챈다(예: status → tatus). 그래서 키가 들어온 것을 확인한 뒤에만 ReadKey를 부르고, 기다리는 동안 취소를 확인한다.
        var buffer = new System.Text.StringBuilder();
        while (true)
        {
            while (!Console.KeyAvailable)
            {
                await Task.Delay(_keyPollInterval, cancellationToken);
            }

            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                await output.WriteLineAsync();
                return buffer.ToString();
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (buffer.Length > 0)
                {
                    buffer.Length--;
                }
            }
            else if (!char.IsControl(key.KeyChar))
            {
                buffer.Append(key.KeyChar);
            }
        }
    }
}

/// <summary>주어진 입력에서 한 줄을 읽는다. 테스트에서 셸 입력과 같은 리더를 넘겨 스크립트 다음 줄을 비밀번호로 쓴다.</summary>
public sealed class LineSecretPrompt(TextReader input) : ISecretPrompt
{
    public Task<string?> ReadSecretAsync(string prompt, CancellationToken cancellationToken) =>
        input.ReadLineAsync(cancellationToken).AsTask();
}
