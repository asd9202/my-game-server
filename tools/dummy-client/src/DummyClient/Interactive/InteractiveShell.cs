using Google.Protobuf;
using MyGame.DummyClient.Session;

namespace MyGame.DummyClient.Interactive;

/// <summary>
/// 한 줄씩 명령을 읽어 실행하는 대화형 모드 루프. 입력·출력을 주입받아 테스트에서 문자열로 대신할 수 있다.
/// </summary>
public sealed class InteractiveShell(CommandRegistry registry, CommandContext context, TextReader input)
{
    private static readonly string[] _exitWords = ["exit", "quit"];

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
        try
        {
            await command.ExecuteAsync(context, args, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            await context.Output.WriteLineAsync($"서버에 연결하지 못했습니다: {ex.Message}");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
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
    }
}
