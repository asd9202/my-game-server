using MyGame.DummyClient.Session;

namespace MyGame.DummyClient.Interactive.Commands;

/// <summary>로그인 결과 출력. 모든 로그인 수단 명령이 같은 형식으로 보여 주도록 공용으로 둔다.</summary>
internal static class LoginOutput
{
    public static async Task WriteAsync(TextWriter output, LoginOutcome outcome)
    {
        if (!outcome.IsSuccess)
        {
            await output.WriteLineAsync($"로그인 실패: {outcome.Failure}");
            return;
        }

        var session = outcome.Session;
        var kind = outcome.IsNewAccount ? "새 계정 생성 + 로그인" : "로그인";
        await output.WriteLineAsync($"{kind} 성공 ({session.Method})");
        await WriteSessionAsync(output, session);
    }

    // 세션 토큰은 비밀이므로 출력하지 않는다(AGENTS.md §4.3). 받았는지 여부와 길이만 보여 준다.
    public static async Task WriteSessionAsync(TextWriter output, AuthSession session)
    {
        await output.WriteLineAsync($"  세션 토큰: 받음 ({session.SessionToken.Length}자, 표시하지 않음)");
        await output.WriteLineAsync($"  만료 시각: {session.ExpiresAt.ToLocalTime():yyyy-MM-dd HH:mm:ss zzz}");
        await output.WriteLineAsync($"  게이트웨이: {session.GatewayEndpoint}");
    }
}
