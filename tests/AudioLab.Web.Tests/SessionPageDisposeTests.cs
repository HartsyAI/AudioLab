using AudioLab.Core.Model;
using AudioLab.Web.Interop;
using AudioLab.Web.Pages;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AudioLab.Web.Tests;

/// <summary>Leaving the project page closes it fully even when a step on the way out fails.</summary>
public sealed class SessionPageDisposeTests
{
    /// <summary>A shortcut listener that throws on stop does not keep the page from closing its hub, and the failure is logged, not thrown.</summary>
    [Fact]
    public async Task AThrowingShortcutListenerDoesNotStopThePageClosingItsHub()
    {
        FakeProjectHub hub = new() { JoinDocument = ProjectJson.Write(Song.Empty()) };
        HttpClient http = new() { BaseAddress = new Uri("http://example.test/") };
        CapturingLogger log = new();
        RenderedMarkup render = await RenderedMarkup.StartAsync<SessionPage>(
            new Dictionary<string, object?> { ["Id"] = "song" },
            services =>
            {
                services.AddSingleton<IProjectHubFactory>(new FakeHubFactory(hub));
                services.AddSingleton<IShortcutListener, ThrowingShortcuts>();
                services.AddSingleton<ILogger<SessionPage>>(log);
                services.AddSingleton<IAutomationModeRules, ScreenAutomationModes>();
                SessionServices.Add(services, http);
            });
        SessionPage page = render.Component<SessionPage>();

        await render.RunAsync(() => page.DisposeAsync().AsTask());

        Assert.True(hub.Disposed);
        Assert.IsType<ObjectDisposedException>(Assert.Single(log.Failures));
        await render.DisposeServicesAsync();
    }

    private sealed class ThrowingShortcuts : IShortcutListener
    {
        public void Listen(Func<KeyChord, bool> handler)
        {
        }

        public void Stop() => throw new ObjectDisposedException("JSObject");
    }

    private sealed class CapturingLogger : ILogger<SessionPage>
    {
        public List<Exception> Failures { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (exception is not null)
            {
                Failures.Add(exception);
            }
        }
    }
}
