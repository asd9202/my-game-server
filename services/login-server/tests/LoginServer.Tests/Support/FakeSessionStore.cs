using MyGame.LoginServer.Sessions;

namespace MyGame.LoginServer.Tests.Support;

internal sealed class FakeSessionStore : ISessionStore
{
    public List<(string Token, long AccountId, TimeSpan Ttl)> Created { get; } = [];

    public Exception? FailWith { get; set; }

    public Task CreateAsync(string token, long accountId, TimeSpan ttl, CancellationToken cancellationToken)
    {
        if (FailWith is not null)
        {
            return Task.FromException(FailWith);
        }

        Created.Add((token, accountId, ttl));
        return Task.CompletedTask;
    }

    public Task<long?> FindAccountIdAsync(string token, CancellationToken cancellationToken) =>
        Task.FromResult(Created.Where(s => s.Token == token).Select(s => (long?)s.AccountId).FirstOrDefault());
}
