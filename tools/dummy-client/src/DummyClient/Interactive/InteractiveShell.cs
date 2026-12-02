using Google.Protobuf;
using MyGame.DummyClient.Session;

namespace MyGame.DummyClient.Interactive;

/// <summary>
/// 한 줄씩 명령을 읽어 실행하는 대화형 모드 루프. 입력·출력을 주입받아 테스트에서 문자열로 대신할 수 있다.
/// </summary>
public sealed class InteractiveShell(CommandRegistry registry, CommandContext context, TextReader input)
{
    private static readonly string[] _exitWords = ["exit", "quit"];

    private readonly Lock _commandLock = new();
    private CancellationTokenSource? _runningCommand;

    /// <summary>
    /// Ctrl+C 처리(다른 스레드에서 불러도 된다). 실행 중인 명령을 취소하고, 프로세스를 계속 살려 둬야 하면 true를 돌려준다.
    /// false면 호출자(Ctrl+C 처리기)가 프로그램을 끝내게 둔다.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>입력 대기 중(실행 중인 명령 없음): false. 평소처럼 종료한다.</item>
    /// <item>첫 Ctrl+C: 명령을 취소하고 true. 프로세스가 바로 죽으면 임시 파일이 남고 받은 새 게스트의 비밀값을 저장하지 못하기 때문이다.
    /// 비밀값 저장은 취소하지 않으므로(<c>ClientSession</c>) 끝까지 마친다.</item>
    /// <item>이미 취소를 요청했는데 또 누름: 취소가 끝나지 않을 때 빠져나갈 수 있도록 false. 단, 비밀값을 저장하는 중이면
    /// 습관적인 연타로 게스트를 잃지 않도록 true를 돌려 저장이 끝날 때까지 미룬다(저장이 끝나면 명령이 끝나 셸로 돌아온다).</item>
    /// </list>
    /// 서버가 계정을 만든 뒤 응답을 받는 도중에 취소되면 비밀값을 받지 못해 그 게스트는 서버에만 남는다. 클라이언트만으로는 막을 수 없는 구간이다.
    /// </remarks>
    public bool CancelRunningCommand()
    {
        lock (_commandLock)
        {
            if (_runningCommand is null)
            {
                return false;
            }

            if (_runningCommand.IsCancellationRequested)
            {
                return context.Session.IsSavingCredential;
            }

            _runningCommand.Cancel();
            return true;
        }
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var output = context.Output;
        await output.WriteLineAsync("더미 클라이언트 대화형 모드. 'help'로 명령 목록, 'exit'로 종료.");

        while (!cancellationToken.IsCancellationRequested)
        {
            await output.WriteAsync($"[{context.Session.Profile}]> ");
            var line = await input.ReadLineAsync(cancellationToken);
            if (line is null)
            {
                // 입력 끝(파이프 입력 종료, Ctrl+D).
                await output.WriteLineAsync();
                return;
            }

            var tokens = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0)
            {
                continue;
            }

            if (tokens.Length == 1 && _exitWords.Contains(tokens[0], StringComparer.OrdinalIgnoreCase))
            {
                return;
            }

            if (!registry.TryResolve(tokens, out var command, out var args))
            {
                await output.WriteLineAsync($"알 수 없는 명령: {line.Trim()} ('help'로 명령 목록 확인)");
                continue;
            }

            await ExecuteSafelyAsync(command, args, cancellationToken);
        }
    }

    // 명령 하나가 실패해도 대화형 세션은 계속되어야 하므로, 예상 가능한 통신 오류는 메시지로 보여 주고 다음 입력을 받는다.
    private async Task ExecuteSafelyAsync(ICommand command, IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        using var commandCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lock (_commandLock)
        {
            _runningCommand = commandCts;
        }

        try
        {
            await command.ExecuteAsync(context, args, commandCts.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException
            && commandCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // 소켓으로 주고받는 도중 취소되면 HttpClient가 OperationCanceledException이 아니라 HttpRequestException을 던지기도 한다.
            // 그래서 예외 종류가 아니라 "사용자가 취소했는지"로 판단해 연결 실패로 오해하지 않게 한다.
            await context.Output.WriteLineAsync("명령을 취소했습니다.");
        }
        catch (HttpRequestException ex)
        {
            await context.Output.WriteLineAsync($"서버에 연결하지 못했습니다: {ex.Message}");
        }
        catch (TaskCanceledException) when (!commandCts.IsCancellationRequested)
        {
            await context.Output.WriteLineAsync("요청 시간이 초과되었습니다.");
        }
        catch (InvalidProtocolBufferException ex)
        {
            await context.Output.WriteLineAsync($"서버 응답을 해석하지 못했습니다: {ex.Message}");
        }
        catch (GuestCredentialSaveException ex)
        {
            await context.Output.WriteLineAsync(ex.Message);
            await context.Output.WriteLineAsync("  이번 실행 동안은 받은 세션으로 계속 쓸 수 있지만, 종료하면 이 게스트로 다시 로그인할 수 없습니다.");
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            // 자격 증명 파일 문제. 메시지에 파일 경로가 들어 있다.
            await context.Output.WriteLineAsync($"자격 증명 파일 오류: {ex.Message}");
        }
        finally
        {
            // Ctrl+C 처리기가 해제된 CTS를 건드리지 않도록 using이 해제하기 전에 비운다.
            lock (_commandLock)
            {
                _runningCommand = null;
            }
        }
    }
}
