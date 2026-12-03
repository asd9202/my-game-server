using MyGame.LoginServer.Auth;

namespace MyGame.LoginServer.Tests.Auth;

public sealed class PasswordPolicyTests
{
    [Theory]
    [InlineData("Alice_01", "alice_01")]
    [InlineData("alice", "alice")]
    // 비ASCII는 바꾸지 않고 남겨 형식 검사에서 거절되게 한다(터키어 İ 등 문화권별 변환을 피한다).
    [InlineData("İstanbul", "İstanbul")]
    public void NormalizeUsername_LowercasesAsciiOnly(string input, string expected) =>
        Assert.Equal(expected, PasswordPolicy.NormalizeUsername(input));

    [Theory]
    [InlineData("abcd", true)]
    [InlineData("a_b_1234567890123456", true)] // 20자
    [InlineData("abc", false)] // 3자
    [InlineData("a_b_12345678901234567", false)] // 21자
    [InlineData("abc-d", false)]
    [InlineData("abcd\n", false)] // 끝 개행으로 정규식 $를 우회하지 못해야 한다
    [InlineData("", false)]
    public void IsValidNewUsername(string username, bool expected) =>
        Assert.Equal(expected, PasswordPolicy.IsValidNewUsername(username));

    [Theory]
    [InlineData("a", true)] // 새 정책(4자)보다 짧아도 DB 형식에는 맞다 → 로그인 조회는 허용
    [InlineData("abc", true)]
    [InlineData("ABC", false)] // 정규화 전 값은 저장 형식이 아니다
    [InlineData("", false)]
    public void IsStoredUsernameFormat(string username, bool expected) =>
        Assert.Equal(expected, PasswordPolicy.IsStoredUsernameFormat(username));

    [Fact]
    public void IsStoredUsernameFormat_RejectsOver64() =>
        Assert.False(PasswordPolicy.IsStoredUsernameFormat(new string('a', 65)));

    [Theory]
    [InlineData(7, false)]
    [InlineData(8, true)]
    [InlineData(128, true)]
    [InlineData(129, false)]
    public void IsValidNewPassword(int length, bool expected) =>
        Assert.Equal(expected, PasswordPolicy.IsValidNewPassword(new string('p', length)));

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(128, true)]
    [InlineData(129, false)]
    public void IsWithinMaxLength(int length, bool expected) =>
        Assert.Equal(expected, PasswordPolicy.IsWithinMaxLength(new string('p', length)));
}
