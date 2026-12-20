using AudioLab.Server.Configuration;
using Microsoft.Extensions.Configuration;

namespace AudioLab.Server.Tests;

public sealed class ConfigurationTests
{
    private const string Secret = "0123456789abcdef0123456789abcdef";

    [Theory]
    [InlineData("Hosted")]
    public void AProxyDoorWithoutASecretDoesNotStart(string kind)
    {
        Dictionary<string, string?> settings = new() { ["urls"] = "http://127.0.0.1:0", ["AudioLab:Door:Kind"] = kind };
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => ServerHost.Build([], settings));
        Assert.Contains("ProxySecret", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ATooShortSecretDoesNotStart()
    {
        Dictionary<string, string?> settings = new()
        {
            ["urls"] = "http://127.0.0.1:0",
            ["AudioLab:Door:Kind"] = "Hosted",
            ["AudioLab:Door:ProxySecret"] = "short",
        };
        Assert.Throws<InvalidOperationException>(() => ServerHost.Build([], settings));
    }

    [Theory]
    [InlineData("audiolab")]
    [InlineData("/audiolab/")]
    [InlineData("/a/../b")]
    [InlineData("/a//b")]
    [InlineData("/a?x=1")]
    [InlineData("/.hidden")]
    public void AMalformedPathBaseDoesNotStart(string pathBase)
    {
        Dictionary<string, string?> settings = new() { ["urls"] = "http://127.0.0.1:0", ["AudioLab:PathBase"] = pathBase };
        Assert.Throws<InvalidOperationException>(() => ServerHost.Build([], settings));
    }

    [Theory]
    [InlineData("Swarm")]
    [InlineData("1")]
    [InlineData("7")]
    public void AnUnknownDoorDoesNotStart(string kind)
    {
        Dictionary<string, string?> settings = new() { ["urls"] = "http://127.0.0.1:0", ["AudioLab:Door:Kind"] = kind, ["AudioLab:Door:ProxySecret"] = Secret };
        Assert.Throws<InvalidOperationException>(() => ServerHost.Build([], settings));
    }

    [Theory]
    [InlineData("Desktop")]
    public void ALoopbackOnlyDoorDoesNotStartOnAnOutwardAddress(string kind)
    {
        Dictionary<string, string?> settings = new()
        {
            ["urls"] = "http://0.0.0.0:0",
            ["AudioLab:Door:Kind"] = kind,
            ["AudioLab:Door:ProxySecret"] = Secret,
        };
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => ServerHost.Build([], settings));
        Assert.Contains("loopback", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("http://127.0.0.1:5280", true)]
    [InlineData("http://localhost:5280", true)]
    [InlineData("http://LOCALHOST:5280", true)]
    [InlineData("https://[::1]:5280", true)]
    [InlineData("http://127.5.5.5:1", true)]
    [InlineData("http://0.0.0.0:5280", false)]
    [InlineData("http://*:5280", false)]
    [InlineData("http://+:5280", false)]
    [InlineData("http://[::]:5280", false)]
    [InlineData("http://192.168.1.4:5280", false)]
    [InlineData("http://example.com", false)]
    [InlineData("ftp://127.0.0.1", false)]
    [InlineData("", false)]
    public void ListenGuardKnowsLoopbackAddresses(string url, bool loopback)
    {
        Assert.Equal(loopback, ListenGuard.IsLoopbackUrl(url));
    }

    [Fact]
    public void ListenGuardFlagsPortsThatBindEveryInterfaceAndKestrelEndpoints()
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["http_ports"] = "8080",
            ["Kestrel:Endpoints:Web:Url"] = "http://0.0.0.0:9000",
        }).Build();
        Assert.Equal(2, ListenGuard.Problems(DoorKind.Desktop, configuration).Count);
        Assert.Empty(ListenGuard.Problems(DoorKind.Hosted, configuration));
    }

    [Fact]
    public void TheHostedDoorMayListenOnAnyInterface()
    {
        Dictionary<string, string?> settings = new()
        {
            ["urls"] = "http://0.0.0.0:0",
            ["AudioLab:Door:Kind"] = "Hosted",
            ["AudioLab:Door:ProxySecret"] = Secret,
        };
        Assert.NotNull(ServerHost.Build([], settings));
    }

    [Theory]
    [InlineData("AudioLab:Storage:Root", "relative/store")]
    [InlineData("AudioLab:Storage:AutosaveDelay", "00:00:00")]
    [InlineData("AudioLab:Storage:MaxFileBytes", "10")]
    public void AStoreSettingThatCouldLoseDataDoesNotStart(string key, string value)
    {
        Dictionary<string, string?> settings = new() { ["urls"] = "http://127.0.0.1:0", [key] = value };
        Assert.Throws<InvalidOperationException>(() => ServerHost.Build([], settings));
    }

    [Fact]
    public void TheAutosaveMaximumCannotBeShorterThanTheDelay()
    {
        Dictionary<string, string?> settings = new()
        {
            ["urls"] = "http://127.0.0.1:0",
            ["AudioLab:Storage:AutosaveDelay"] = "00:00:10",
            ["AudioLab:Storage:AutosaveMaxDelay"] = "00:00:05",
        };
        Assert.Throws<InvalidOperationException>(() => ServerHost.Build([], settings));
    }

    [Theory]
    [InlineData("AudioLab:Storage:MaxFileBytes", "536870913")]
    [InlineData("AudioLab:Storage:MaxFileBytes", "2147483648")]
    [InlineData("AudioLab:Storage:MaxProjectsPerUser", "0")]
    [InlineData("AudioLab:MaxRequestBodyBytes", "100")]
    [InlineData("AudioLab:MaxRequestBodyBytes", "1073741824")]
    public void ALimitOutsideItsBoundsDoesNotStart(string key, string value)
    {
        Dictionary<string, string?> settings = new() { ["urls"] = "http://127.0.0.1:0", [key] = value };
        Assert.Throws<InvalidOperationException>(() => ServerHost.Build([], settings));
    }

    [Fact]
    public void TheDefaultFileLimitIsFarBelowTheHardLimit()
    {
        Assert.Equal(32L * 1024 * 1024, new AudioLab.Server.Store.StoreOptions().MaxFileBytes);
        Assert.True(AudioLab.Server.Store.StoreOptions.MaxFileBytesLimit < int.MaxValue);
    }

    [Theory]
    [InlineData("AudioLab:HubMaxCommandChars", "100")]
    [InlineData("AudioLab:HubMaxCommandChars", "16777217")]
    [InlineData("AudioLab:HubSendTimeout", "00:00:00.010")]
    [InlineData("AudioLab:HubSendTimeout", "00:10:00")]
    public void AHubLimitOutsideItsBoundsDoesNotStart(string key, string value)
    {
        Dictionary<string, string?> settings = new() { ["urls"] = "http://127.0.0.1:0", [key] = value };
        Assert.Throws<InvalidOperationException>(() => ServerHost.Build([], settings));
    }

    [Fact]
    public void TheHubMessageLimitHoldsACommandOfTheLimitAtTheWorstJsonEscaping()
    {
        AudioLab.Server.Configuration.AudioLabOptions options = new();
        Assert.True(options.HubMaxMessageBytes >= (long)options.HubMaxCommandChars * 6);
        Assert.True(options.HubMaxCommandChars <= AudioLab.Core.Model.ProjectLimits.MaxCommandLength);
    }
}
