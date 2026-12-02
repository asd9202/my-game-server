using System.Globalization;
using MyGame.DummyClient.Network;

namespace MyGame.DummyClient.Tests;

public sealed class AppOptionsTests
{
    [Fact]
    public void NoArgs_UsesDefaults()
    {
        Assert.True(AppOptions.TryParse([], out var options, out var error));

        Assert.Null(error);
        Assert.Equal(AppOptions.DefaultLoginUrl, options.LoginUrl);
        Assert.Equal(AppOptions.DefaultProfile, options.Profile);
        Assert.Equal(AppOptions.DefaultTimeoutSeconds, options.TimeoutSeconds);
        Assert.Null(options.Scenario);
        Assert.Equal(1, options.Count);
        Assert.Equal(1, options.Concurrency);
    }

    [Fact]
    public void AllOptions_AreParsed()
    {
        string[] args =
        [
            "--login-url", "http://localhost:6000", "--profile", "alice", "--credentials-file", "creds.json",
            "--timeout-seconds", "3", "--scenario", "guest-login", "--count", "5", "--concurrency", "2",
        ];

        Assert.True(AppOptions.TryParse(args, out var options, out _));

        Assert.Equal(new Uri("http://localhost:6000"), options.LoginUrl);
        Assert.Equal("alice", options.Profile);
        Assert.Equal("creds.json", options.CredentialsFile);
        Assert.Equal(3, options.TimeoutSeconds);
        Assert.Equal("guest-login", options.Scenario);
        Assert.Equal(5, options.Count);
        Assert.Equal(2, options.Concurrency);
    }

    [Theory]
    [InlineData("--count", "0")]
    [InlineData("--count", "-1")]
    [InlineData("--concurrency", "abc")]
    [InlineData("--timeout-seconds", "3601")]
    [InlineData("--timeout-seconds", "3000000")]
    [InlineData("--login-url", "localhost:5080")]
    [InlineData("--login-url", "ftp://localhost")]
    [InlineData("--unknown", "x")]
    public void InvalidValue_IsRejected(string name, string value)
    {
        Assert.False(AppOptions.TryParse([name, value], out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void MaxTimeout_IsAccepted_AndUsableByHttpClient()
    {
        Assert.True(AppOptions.TryParse(["--timeout-seconds", AppOptions.MaxTimeoutSeconds.ToString(CultureInfo.InvariantCulture)], out var options, out _));

        using var client = LoginApiClient.CreateHttpClient(AppOptions.DefaultLoginUrl, TimeSpan.FromSeconds(options.TimeoutSeconds));
        Assert.Equal(TimeSpan.FromSeconds(AppOptions.MaxTimeoutSeconds), client.Timeout);
    }

    [Fact]
    public void MissingValue_IsRejected()
    {
        Assert.False(AppOptions.TryParse(["--profile"], out _, out var error));
        Assert.Contains("--profile", error, StringComparison.Ordinal);
    }
}
