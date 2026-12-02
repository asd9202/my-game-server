using System.Collections.Concurrent;

namespace MyGame.DummyClient.Session;

/// <summary>
/// 프로세스 안에서만 유지되는 보관소. 시나리오 봇처럼 실행이 끝나면 버려도 되는 게스트에 쓴다.
/// 여러 봇이 동시에 쓸 수 있도록 스레드 안전하다.
/// </summary>
public sealed class InMemoryGuestCredentialStore : IGuestCredentialStore
{
    private readonly ConcurrentDictionary<string, GuestCredential> _credentials = new(StringComparer.Ordinal);

    public Task<GuestCredential?> FindAsync(string profile, CancellationToken cancellationToken) =>
        Task.FromResult(_credentials.GetValueOrDefault(profile));

    public Task SaveAsync(string profile, GuestCredential credential, CancellationToken cancellationToken)
    {
        _credentials[profile] = credential;
        return Task.CompletedTask;
    }

    public Task<bool> RemoveAsync(string profile, CancellationToken cancellationToken) =>
        Task.FromResult(_credentials.TryRemove(profile, out _));
}
