using AudioLab.Core.Commands;
using AudioLab.Core.Model;
using AudioLab.Core.Realtime;
using AudioLab.Web.Screens;
using AudioLab.Web.Services;
using AudioLab.Web.Session;

namespace AudioLab.Web.Tests;

/// <summary>Arrangement edit modes affect placement without removing the grid used for musical edits.</summary>
public sealed class PlacementTests
{
    /// <summary>Drag, nudge and musical snap respect different placement rules in Slip.</summary>
    [Theory]
    [InlineData(EditMode.Grid, 1.5, 0.5)]
    [InlineData(EditMode.Shuffle, 1.5, 0.5)]
    [InlineData(EditMode.Slip, 1.38, 0.01)]
    public void DragAndNudgeRespectMode(EditMode mode, double placed, double step)
    {
        AudioClip clip = Song.Audio("a", 0, 1);
        ProjectDocument song = Song.Empty().With(Song.NewTrack("t", 64, clip));
        song = song with { View = song.View with { Grid = "0.5s", EditMode = mode } };
        TimelineGeometry geometry = TimelineGeometry.Default;
        ClipDrag drag = new(song, clip.Id, geometry, TrackLayout.Of(song), geometry.X(0) + 1, 30);
        drag.Move(geometry.X(1.38) + 1, 30);
        Assert.Equal(placed, drag.TargetStart, 6);
        Assert.Equal(step, ClipMoves.Nudge(song, clip.Id, "ArrowRight")!.Value.Start, 6);
        Assert.Equal(1.5, new GridSnap(song).Snap(1.38), 6);
        Assert.Equal(0, new GridSnap(song).Place(-1));
    }

    /// <summary>Changing a grid in Slip turns on snap in the same command. Shuffle is preserved.</summary>
    [Theory]
    [InlineData(EditMode.Slip, EditMode.Grid)]
    [InlineData(EditMode.Grid, null)]
    [InlineData(EditMode.Shuffle, null)]
    public async Task SelectingAGridSendsOnlyTheChangedFields(EditMode initial, EditMode? expected)
    {
        FakeProjectHub hub = new();
        CommandRegistry registry = CoreCommands.CreateRegistry();
        await using LiveProject live = new(new FakeHubFactory(hub), new CommandSender(registry));
        await live.OpenAsync("song");
        hub.Reply = new CommandReply(true, true, 1, [], []);
        SessionActions actions = new() { CanEdit = true, SetPlacement = new SessionEditor(live).SetPlacementAsync };
        ProjectView view = Song.Empty().View with { EditMode = initial };
        using HttpClient http = new() { BaseAddress = new Uri("http://example.test/") };
        RenderedMarkup render = await RenderedMarkup.StartAsync<PlacementDialog>(
            new Dictionary<string, object?> { ["View"] = view, ["Actions"] = actions }, services => SessionServices.Add(services, http));
        try
        {
            PlacementDialog dialog = render.Component<PlacementDialog>();
            await render.RunAsync(() => dialog.ChooseGrid("1/8t"));
            await render.RunAsync(dialog.ApplyAsync);
            await render.RunAsync(dialog.ApplyAsync);
            (string name, string json, string? _) = Assert.Single(hub.Sent);
            Assert.Equal("project_set_view", name);
            SetProjectView sent = Assert.IsType<SetProjectView>(registry.Parse(name, json).Command);
            Assert.Equal("1/8t", sent.Grid);
            Assert.Equal(expected, sent.EditMode);
            Assert.Null(sent.Ruler);
        }
        finally
        {
            render.TakeDown();
            await render.DisposeServicesAsync();
        }
    }
}
