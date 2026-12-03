using MyGame.DummyClient.Session;

namespace MyGame.DummyClient.Interactive;

/// <summary>명령이 실행될 때 쓸 수 있는 것들.</summary>
/// <param name="SecretPrompt">비밀번호 입력. 출력(<paramref name="Output"/>)에 남기지 않고 받는다.</param>
public sealed record CommandContext(ClientSession Session, TextWriter Output, ISecretPrompt SecretPrompt);

/// <summary>
/// 대화형 모드 명령 하나. 명령은 입력을 해석해 <see cref="ClientSession"/> 기능을 호출하고 결과를 출력하는 일만 한다.
/// </summary>
/// <remarks>
/// 새 기능은 명령 클래스를 하나 추가하고 <see cref="CommandRegistry.CreateDefault"/>에 등록한다.
/// 예: 소셜 로그인은 <c>login google</c>, 계정 연동은 <c>link google</c>.
/// </remarks>
public interface ICommand
{
    /// <summary>공백으로 구분된 명령 이름. 여러 단어일 수 있다(예: <c>login guest</c>).</summary>
    string Name { get; }

    /// <summary>help에 보일 인자 형식(이름 뒤 부분). 인자가 없으면 빈 문자열.</summary>
    string Usage { get; }

    string Description { get; }

    Task ExecuteAsync(CommandContext context, IReadOnlyList<string> args, CancellationToken cancellationToken);
}
