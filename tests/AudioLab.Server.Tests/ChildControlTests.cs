using System.Net;
using AudioLab.Server.Configuration;
using AudioLab.Server.Doors;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace AudioLab.Server.Tests;

public sealed class ChildControlTests
{
    internal const string ControlSecret = "test-only_child-secret-AudioLab-1234";
    private const string ProxySecret = "0123456789abcdef0123456789abcdef";

    private static Dictionary<string, string?> Settings(string? secret = ControlSecret) => new()
    {
        ["urls"] = "http://127.0.0.1:0",
        ["AudioLab:Door:Kind"] = "Swarm",
        ["AudioLab:Door:ProxySecret"] = ProxySecret,
        ["AudioLab:Child:Secret"] = secret,
    };

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("0123456789abcdef0123456789abcde")]
    [InlineData(ProxySecret)]
    [InlineData("space in a secret of more than 32 characters")]
    public void LaunchRefusesMissingInvalidAndReusedSecrets(string? value)
    {
        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() => ServerHost.Build([], Settings(value)));
        Assert.Contains("AudioLab:Child:Secret", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(ProxySecret, failure.Message, StringComparison.Ordinal);
        if (!string.IsNullOrEmpty(value))
        {
            Assert.DoesNotContain(value, failure.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("SecretHeader")]
    [InlineData("UserHeader")]
    public void HeaderNamesCannotAliasControl(string name)
    {
        Dictionary<string, string?> settings = Settings();
        settings["AudioLab:Door:" + name] = "x-audiolab-child-secret";
        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() => ServerHost.Build([], settings));
        Assert.Contains("control header", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnlySwarmRegistersControlAndOptionsNeverPrintSecrets()
    {
        await using RunningServer desktop = await RunningServer.StartAsync();
        Assert.Null(desktop.Services.GetService<ChildControl>());
        await using RunningServer swarm = await RunningServer.StartAsync(Settings());
        AudioLabOptions options = swarm.Services.GetRequiredService<AudioLabOptions>();
        Assert.DoesNotContain(ProxySecret, options.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(ControlSecret, options.ToString(), StringComparison.Ordinal);
        ChildControl control = swarm.Services.GetRequiredService<ChildControl>();
        DefaultHttpContext request = LocalRequest();
        Assert.True(control.Allows(request));
        request.Request.Headers[ChildOptions.SecretHeader] = ProxySecret;
        Assert.False(control.Allows(request));
        request.Request.Headers[ChildOptions.SecretHeader] = new[] { ControlSecret, ControlSecret };
        Assert.False(control.Allows(request));
        request.Request.Headers.Remove(ChildOptions.SecretHeader);
        request.Request.Headers["X-AudioLab-Secret"] = ProxySecret;
        request.Request.Headers["X-AudioLab-User"] = "alice";
        Assert.False(control.Allows(request));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("192.0.2.1", false)]
    [InlineData("::1", true)]
    [InlineData("127.0.0.1", true)]
    public async Task OnlyLocalRequestsWithoutBrowserOriginAreAllowed(string? address, bool allowed)
    {
        await using RunningServer server = await RunningServer.StartAsync(Settings());
        ChildControl control = server.Services.GetRequiredService<ChildControl>();
        DefaultHttpContext request = LocalRequest();
        request.Connection.RemoteIpAddress = address is null ? null : IPAddress.Parse(address);
        Assert.Equal(allowed, control.Allows(request));
        request.Request.Headers["Sec-Fetch-Site"] = "none";
        Assert.Equal(allowed, control.Allows(request));
        request.Request.Headers.Origin = "http://127.0.0.1";
        Assert.False(control.Allows(request));
        request.Request.Headers.Remove("Origin");
        request.Request.Headers["Sec-Fetch-Site"] = "same-origin";
        Assert.False(control.Allows(request));
        request.Request.Headers["Sec-Fetch-Site"] = new[] { "none", "none" };
        Assert.False(control.Allows(request));
    }

    private static DefaultHttpContext LocalRequest()
    {
        DefaultHttpContext context = new();
        context.Connection.RemoteIpAddress = IPAddress.Loopback;
        context.Request.Headers[ChildOptions.SecretHeader] = ControlSecret;
        return context;
    }
}
