using AudioLab.Core.Model;
using AudioLab.Web.Components;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace AudioLab.Web.Tests;

/// <summary>A track's pan knob on the channel strip: a key sends the track and its new pan, and the knob then shows the pan the model holds.</summary>
public sealed class ChannelStripPanTests
{
    private static Dictionary<string, object?> Parameters(double pan, bool editable, List<(TrackId Track, double Pan)>? sent)
    {
        Dictionary<string, object?> parameters = new()
        {
            ["Name"] = "Drums",
            ["ColorToken"] = "var(--track-1)",
            ["Track"] = TrackId.From("t1"),
            ["Pan"] = pan,
            ["Editable"] = editable,
            ["Reason"] = editable ? null : "Offline.",
        };
        if (sent is not null)
        {
            parameters["OnTrackPan"] = EventCallback.Factory.Create<(TrackId Track, double Pan)>(new object(), change => sent.Add(change));
        }
        return parameters;
    }

    /// <summary>An arrow key on the knob sends the track with a pan to the right, and the pan the model then holds is what the knob shows.</summary>
    [Fact]
    public async Task AnArrowKeySendsThePanAndTheKnobShowsTheModel()
    {
        List<(TrackId Track, double Pan)> sent = [];
        RenderedMarkup strip = await RenderedMarkup.StartAsync<ChannelStrip>(Parameters(0, true, sent));

        Assert.Contains("slider", strip.Values("role"));
        await strip.RaiseAsync("onkeydown", new KeyboardEventArgs { Key = "ArrowRight" });
        await UntilAsync(() => sent.Count == 1);

        (TrackId track, double pan) = Assert.Single(sent);
        Assert.Equal(TrackId.From("t1"), track);
        Assert.True(pan > 0 && pan <= 1, $"pan {pan}");

        // The model answers with the pan that was sent, and then another client moves it on.
        await strip.RenderAgainAsync(Parameters(pan, true, sent));
        Assert.Equal(TrackText.Pan(pan), strip.Values("aria-valuetext")[^1]);
        await strip.RenderAgainAsync(Parameters(0.5, true, sent));

        Assert.Equal("R50", strip.Values("aria-valuetext")[^1]);
        Assert.Equal("75", strip.Values("aria-valuenow")[^1]);
        await strip.DisposeServicesAsync();
    }

    /// <summary>A strip that cannot edit keeps its knob in reach with the reason, and a key on it sends nothing.</summary>
    [Fact]
    public async Task AKnobThatCannotEditSaysWhyAndSendsNothing()
    {
        List<(TrackId Track, double Pan)> sent = [];
        RenderedMarkup strip = await RenderedMarkup.StartAsync<ChannelStrip>(Parameters(0, false, sent));

        await strip.RaiseAsync("onkeydown", new KeyboardEventArgs { Key = "ArrowRight" });
        await strip.RunAsync(() => { });

        Assert.Empty(sent);
        Assert.True(strip.AttributeOfElementNamed("Pan of Drums", "aria-disabled", "true"));
        Assert.True(strip.TitleOfElementNamed("Pan of Drums", "Offline."));
        await strip.DisposeServicesAsync();
    }

    /// <summary>Without a handler for the pan the knob is shown only, as the master's is.</summary>
    [Fact]
    public async Task WithoutAHandlerTheKnobIsShownOnly()
    {
        RenderedMarkup strip = await RenderedMarkup.OfAsync<ChannelStrip>(Parameters(-0.25, true, null));

        Assert.Contains("Pan of Drums L25", strip.Values("aria-label"));
        Assert.DoesNotContain("slider", strip.Values("role"));
    }

    // Waits for a condition the handler reaches on another task; fails rather than waits for ever.
    private static async Task UntilAsync(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 200 && !condition(); attempt++)
        {
            await Task.Delay(5);
        }
    }
}
