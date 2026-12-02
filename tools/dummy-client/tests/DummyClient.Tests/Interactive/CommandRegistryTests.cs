using MyGame.DummyClient.Interactive;

namespace MyGame.DummyClient.Tests.Interactive;

public sealed class CommandRegistryTests
{
    private sealed class StubCommand(string name) : ICommand
    {
        public string Name => name;

        public string Usage => "";

        public string Description => "";

        public Task ExecuteAsync(CommandContext context, IReadOnlyList<string> args, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    [Fact]
    public void Resolve_PrefersLongestMatchingName_AndReturnsRemainingArgs()
    {
        var registry = new CommandRegistry();
        var login = new StubCommand("login");
        var loginGuest = new StubCommand("login guest");
        registry.Register(login);
        registry.Register(loginGuest);

        Assert.True(registry.TryResolve(["LOGIN", "guest", "--new"], out var command, out var args));
        Assert.Same(loginGuest, command);
        Assert.Equal(["--new"], args);

        Assert.True(registry.TryResolve(["login", "other"], out command, out args));
        Assert.Same(login, command);
        Assert.Equal(["other"], args);
    }

    [Fact]
    public void Resolve_UnknownCommand_ReturnsFalse()
    {
        var registry = new CommandRegistry();
        registry.Register(new StubCommand("login guest"));

        Assert.False(registry.TryResolve(["login"], out _, out _));
        Assert.False(registry.TryResolve(["link", "guest"], out _, out _));
    }

    [Fact]
    public void Register_DuplicateName_Throws()
    {
        var registry = new CommandRegistry();
        registry.Register(new StubCommand("login guest"));

        Assert.Throws<InvalidOperationException>(() => registry.Register(new StubCommand("Login  Guest")));
    }
}
