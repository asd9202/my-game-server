using System.Buffers.Text;
using System.Security.Cryptography;

namespace MyGame.LoginServer.Security;

/// <summary>추측할 수 없는 식별자·비밀값·세션 토큰을 만든다.</summary>
public static class RandomTokens
{
    /// <summary>
    /// 암호학적 난수 <paramref name="byteCount"/>바이트를 base64url(패딩 없음) 문자열로 만든다.
    /// base64url은 URL·헤더·Valkey 키에 그대로 넣어도 안전한 문자만 쓴다.
    /// </summary>
    public static string Create(int byteCount) => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(byteCount));
}
