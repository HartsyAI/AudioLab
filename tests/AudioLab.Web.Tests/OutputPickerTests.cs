using AudioLab.Web.Components;
using AudioLab.Web.Interop;
using AudioLab.Web.Services;

namespace AudioLab.Web.Tests;

/// <summary>Output selection uses the existing engine and never issues a transport or project command.</summary>
public sealed class OutputPickerTests
{
    private readonly FakeAudioHost _host = new();

    private PlaybackService Service() =>
        new(_host, new HttpClient { BaseAddress = new Uri("http://example.test/audiolab/") }, TimeProvider.System);

    /// <summary>When routing is unsupported the master says why, without trying to boot a worker.</summary>
    [Fact]
    public async Task UnsupportedBrowserUsesTheSystemDefault()
    {
        using PlaybackService playback = Service();
        Assert.Null(playback.Outputs);
        await Assert.ThrowsAsync<AudioHostException>(() => playback.RouteAsync(AudioOutput.Default));
        Assert.Empty(_host.Calls);
        RenderedMarkup strip = await RenderedMarkup.OfAsync<OutputPicker>(new Dictionary<string, object?>());
        Assert.Equal("true", Assert.Single(strip.Values("aria-disabled")));
        Assert.True(strip.TitleOfElementNamed("Audio output", "This browser uses the system output."));
    }

    /// <summary>Choosing a speaker and then resetting reuses the worker and leaves transport stopped.</summary>
    [Fact]
    public async Task RouteAndReset()
    {
        _host.CanRoute = true;
        using PlaybackService playback = Service();
        await playback.RouteAsync(new AudioOutput("speaker", "Headphones"));
        await playback.RouteAsync(AudioOutput.Default);
        Assert.Equal(["speaker", string.Empty], _host.Outputs);
        Assert.Single(_host.Calls, call => call.StartsWith("start ", StringComparison.Ordinal));
        Assert.DoesNotContain("play", _host.Calls);
        Assert.Empty(_host.Documents);
    }

    /// <summary>An outstanding switch cannot race another. A failure permits another attempt.</summary>
    [Fact]
    public async Task ARejectedSwitchDoesNotBlockRetry()
    {
        _host.CanRoute = true;
        _host.OutputGate = new TaskCompletionSource();
        using PlaybackService playback = Service();
        Task routing = playback.RouteAsync(new AudioOutput("first", "Headphones"));
        await Assert.ThrowsAsync<AudioHostException>(() => playback.RouteAsync(new AudioOutput("second", "Speakers")));
        _host.OutputGate.SetException(new AudioHostException("Disconnected"));
        await Assert.ThrowsAsync<AudioHostException>(() => routing);
        _host.OutputGate = null;
        await playback.RouteAsync(AudioOutput.Default);
        Assert.Equal([string.Empty], _host.Outputs);
    }

    /// <summary>A completion from the old context cannot report success after worker failure.</summary>
    [Fact]
    public async Task LosingTheWorkerEndsTheSwitch()
    {
        _host.CanRoute = true;
        _host.OutputGate = new TaskCompletionSource();
        using PlaybackService playback = Service();
        Task routing = playback.RouteAsync(AudioOutput.Default);
        _host.Fail("Worker stopped");
        _host.OutputGate.SetResult();
        await Assert.ThrowsAsync<AudioHostException>(() => routing);
    }
}
