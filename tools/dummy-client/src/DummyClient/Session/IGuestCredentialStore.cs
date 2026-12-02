namespace MyGame.DummyClient.Session;

/// <summary>
/// 프로필 이름별 게스트 자격 증명 보관소. 실제 게임 클라이언트의 "기기에 저장"에 해당한다.
/// 프로필은 한 PC에서 여러 게스트 유저를 흉내 내기 위한 이름이다.
/// </summary>
public interface IGuestCredentialStore
{
    Task<GuestCredential?> FindAsync(string profile, CancellationToken cancellationToken);

    Task SaveAsync(string profile, GuestCredential credential, CancellationToken cancellationToken);

    /// <summary>저장된 값이 있어 지웠으면 true.</summary>
    Task<bool> RemoveAsync(string profile, CancellationToken cancellationToken);
}
