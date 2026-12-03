using System.Text.RegularExpressions;

namespace MyGame.LoginServer.Auth;

/// <summary>
/// 아이디·비밀번호 정책 (ADR 0005). 새로 만들거나 연동할 때는 엄격한 정책을, 기존 계정 로그인에는 저장 형식만 확인해
/// 나중에 정책을 강화해도 이미 가입한 유저가 로그인하지 못하는 일이 없게 한다.
/// </summary>
public static partial class PasswordPolicy
{
    public const int MinNewUsernameLength = 4;
    public const int MaxNewUsernameLength = 20;
    // NIST SP 800-63B: 최소 8자, 조합 규칙(대문자·특수문자 강제)은 두지 않는다.
    public const int MinNewPasswordLength = 8;
    // 긴 패스프레이즈는 허용하되, 해시 입력 크기에 상한을 둬 거대한 입력으로 CPU를 쓰게 하지 못하게 한다.
    public const int MaxPasswordLength = 128;

    /// <summary>
    /// 영문 대문자만 소문자로 바꾼다. "Alice"와 "alice"가 다른 아이디로 갈리지 않게 하기 위해서다.
    /// 비ASCII 문자는 바꾸지 않고 남겨 두어 형식 검사에서 거절되게 한다(유니코드 소문자 변환은 문화권마다 달라 쓰지 않는다).
    /// </summary>
    public static string NormalizeUsername(string username) =>
        string.Create(username.Length, username, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                var c = source[i];
                span[i] = char.IsAsciiLetterUpper(c) ? char.ToLowerInvariant(c) : c;
            }
        });

    /// <summary>DB에 저장될 수 있는 형식인지(V0001 CHECK 제약과 같은 규칙). 아니면 존재할 수 없는 아이디다.</summary>
    public static bool IsStoredUsernameFormat(string normalizedUsername) => StoredUsernameRegex().IsMatch(normalizedUsername);

    public static bool IsValidNewUsername(string normalizedUsername) =>
        normalizedUsername.Length is >= MinNewUsernameLength and <= MaxNewUsernameLength
        && StoredUsernameRegex().IsMatch(normalizedUsername);

    /// <summary>로그인 시 검증할 가치가 있는 비밀번호인지(비어 있지 않고 상한 이하).</summary>
    public static bool IsWithinMaxLength(string password) => password.Length is > 0 and <= MaxPasswordLength;

    public static bool IsValidNewPassword(string password) =>
        password.Length is >= MinNewPasswordLength and <= MaxPasswordLength;

    // \z: $는 끝의 개행 하나를 허용하므로 문자열 끝을 정확히 가리키는 \z를 쓴다.
    [GeneratedRegex(@"^[a-z0-9_]{1,64}\z")]
    private static partial Regex StoredUsernameRegex();
}
