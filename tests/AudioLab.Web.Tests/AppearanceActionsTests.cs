using AudioLab.Core.Commands;
using AudioLab.Core.Model;
using AudioLab.Core.Realtime;
using AudioLab.Web.Screens;
using AudioLab.Web.Services;

namespace AudioLab.Web.Tests;

/// <summary>Checks the wire contract for the track number's appearance controls.</summary>
public sealed class AppearanceActionsTests
{
    /// <summary>Each confirmation sends a single typed edit to the original track, including a null icon when clearing it.</summary>
    [Fact]
    public async Task TrackAppearanceUsesTheExistingTrackCommands()
    {
        FakeProjectHub hub = new();
        CommandRegistry registry = CoreCommands.CreateRegistry();
        await using LiveProject live = new(new FakeHubFactory(hub), new CommandSender(registry));
        await live.OpenAsync("song");
        hub.Reply = new CommandReply(true, true, 1, [], []);
        AppearanceActions actions = AppearanceActions.For(live);
        TrackId target = TrackId.From("t1");
        await actions.Color(target, "#123456");
        await actions.Height(target, 160);
        await actions.Icon(target, "FX");
        await actions.Icon(target, null);
        Assert.Equal(4, hub.Sent.Count);
        Command[] sent = [.. hub.Sent.Select(item => registry.Parse(item.Command, item.Json).Command!)];
        SetTrackColor color = Assert.IsType<SetTrackColor>(sent[0]);
        Assert.Equal((target, "#123456"), (color.Track, color.Color));
        SetTrackHeight height = Assert.IsType<SetTrackHeight>(sent[1]);
        Assert.Equal((target, 160.0), (height.Track, height.Height));
        Assert.Equal("FX", Assert.IsType<SetTrackIcon>(sent[2]).Icon);
        Assert.Null(Assert.IsType<SetTrackIcon>(sent[3]).Icon);
    }
}
