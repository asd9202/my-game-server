using MyGame.DummyClient.Session;

namespace MyGame.DummyClient.Interactive.Commands;

/// <summary><c>login guest</c>: 저장된 게스트로 재로그인하거나, 없으면 새 게스트를 만든다.</summary>
public sealed class LoginGuestCommand : ICommand
{
    private const string NewFlag = "--new";
    private const string NoTermsFlag = "--no-terms";
    private const string MarketingFlag = "--marketing";

    private static readonly string[] _allowedFlags = [NewFlag, NoTermsFlag, MarketingFlag];

    public string Name => "login guest";

    public string Usage => $"[{NewFlag}] [{NoTermsFlag}] [{MarketingFlag}]";

    public string Description =>
        $"게스트 로그인. 저장된 게스트가 있으면 재로그인, 없으면 새로 생성. {NewFlag}: 새 게스트 강제 생성, "
        + $"{NoTermsFlag}: 약관 미동의로 생성 요청, {MarketingFlag}: 마케팅 수신 동의";

    public async Task ExecuteAsync(CommandContext context, IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        if (!CommandFlags.TryParse(args, _allowedFlags, out var flags, out var error))
        {
            await context.Output.WriteLineAsync($"{error}\n사용법: {Name} {Usage}");
            return;
        }

        var options = new GuestLoginOptions(
            CreateNew: flags.Has(NewFlag), AgreeTerms: !flags.Has(NoTermsFlag), AgreeMarketing: flags.Has(MarketingFlag));

        var stored = await context.Session.FindStoredGuestAsync(cancellationToken);
        if (stored is not null && options.CreateNew)
        {
            await context.Output.WriteLineAsync($"새 게스트를 만들면 저장된 게스트({stored.GuestId})는 덮어씁니다.");
        }
        else if (stored is not null)
        {
            await context.Output.WriteLineAsync($"저장된 게스트({stored.GuestId})로 재로그인합니다.");
            if (flags.Has(NoTermsFlag) || flags.Has(MarketingFlag))
            {
                // 약관·마케팅 동의는 계정 생성 요청에만 들어간다. 재로그인에서 무시된다는 걸 알려 결과를 오해하지 않게 한다.
                await context.Output.WriteLineAsync($"  {NoTermsFlag}, {MarketingFlag} 는 새 게스트를 만들 때만 적용됩니다({NewFlag}와 함께 사용).");
            }
        }
        else
        {
            await context.Output.WriteLineAsync("저장된 게스트가 없어 새 게스트를 만듭니다.");
        }

        var outcome = await context.Session.LoginAsGuestAsync(options, cancellationToken);
        await LoginOutput.WriteAsync(context.Output, outcome);

        if (outcome.IsSuccess && outcome.IsNewAccount)
        {
            // 로그인과 저장은 이미 끝났다. 여기서 Ctrl+C로 취소되면 성공 뒤에 "명령을 취소했습니다"가 붙어
            // 생성이 취소된 것처럼 보이고, 사용자가 --new를 다시 실행해 방금 저장한 게스트를 덮어쓸 수 있다. 그래서 취소하지 않는다.
            var created = await context.Session.FindStoredGuestAsync(CancellationToken.None);
            await context.Output.WriteLineAsync($"  게스트 ID: {created?.GuestId} (비밀값은 로컬에 저장, 표시하지 않음)");
        }
    }
}
