using AudioLab.Core.Commands;
using AudioLab.Core.Model;
using AudioLab.Web.Services;

namespace AudioLab.Web.Tests;

/// <summary>The drum pattern edits: a refusal from the server comes back as its own words, and nothing is claimed as applied.</summary>
public sealed class BeatEditorTests
{
    private readonly FakeProjectHub _hub = new()
    {
        JoinDocument = ProjectJson.Write(Song.Empty().With(Song.NewTrack("t1"))),
    };

    private async Task<BeatEditor> OpenAsync()
    {
        LiveProject live = new(new FakeHubFactory(_hub), new CommandSender(CoreCommands.CreateRegistry()));
        await live.OpenAsync("song");
        _hub.Calls.Clear();
        return new BeatEditor(live);
    }

    /// <summary>A generated drum sample and its lane arrive together, even when the description crosses a surrogate pair.</summary>
    [Fact]
    public async Task PadAddsTheFileAndNameTogether()
    {
        BeatEditor editor = await OpenAsync();
        MediaId file = MediaId.From("med_kick");
        await editor.AddPadAsync("  Kick\nwith a tail 🎵 sharp  ", file);
        (string command, string json, _) = Assert.Single(_hub.Sent);
        Assert.Equal("beat_lane_add", command);
        AddBeatLane lane = Assert.IsType<AddBeatLane>(CoreCommands.CreateRegistry().Parse(command, json).Command);
        Assert.Equal(file, lane.Media);
        Assert.Equal("Kick with a tail", lane.Name);
    }

    /// <summary>Changing a pad's file and clearing it each send one absolute edit, with no change to the step pattern.</summary>
    [Fact]
    public async Task SetAndClearSampleOnlySendTheLaneAndMedia()
    {
        BeatEditor editor = await OpenAsync();
        _hub.Reply = FakeProjectHub.Refused(CommandErrorCode.NotFound, "File missing.");
        BeatLaneId lane = BeatLaneId.From("bln_kick");
        MediaId file = MediaId.From("med_sample");
        EditResult answer = await editor.SetLaneMediaAsync(lane, file);
        Assert.Equal("File missing.", answer.Refusal);
        await editor.SetLaneMediaAsync(lane, null);
        Assert.Equal(2, _hub.Sent.Count);
        for (int i = 0; i < _hub.Sent.Count; i++)
        {
            (string command, string json, _) = _hub.Sent[i];
            Assert.Equal("beat_lane_set_media", command);
            SetBeatLaneMedia sent = Assert.IsType<SetBeatLaneMedia>(CoreCommands.CreateRegistry().Parse(command, json).Command);
            Assert.Equal(lane, sent.Lane);
            Assert.Equal(i == 0 ? file : null, sent.Media);
        }
    }

    /// <summary>A lane the server does not have is refused with the server's own words, and the edit is not applied.</summary>
    [Fact]
    public async Task ARefusedRenameShowsTheServersWords()
    {
        BeatEditor editor = await OpenAsync();
        _hub.Reply = FakeProjectHub.Refused(CommandErrorCode.NotFound, "There is no drum lane with the id bln_gone.");

        EditResult result = await editor.RenameLaneAsync(BeatLaneId.From("bln_gone"), "Kick");

        Assert.False(result.Succeeded);
        Assert.Equal("There is no drum lane with the id bln_gone.", result.Refusal);
    }

    /// <summary>A swing the server refuses is shown in its words too, not replaced by the client's guess.</summary>
    [Fact]
    public async Task ARefusedSwingShowsTheServersWords()
    {
        BeatEditor editor = await OpenAsync();
        _hub.Reply = FakeProjectHub.Refused(CommandErrorCode.Invalid, "swing must be from 0 to 1.");

        EditResult result = await editor.SetSwingAsync(0.5);

        Assert.False(result.Succeeded);
        Assert.Equal("Swing must be from 0 to 1.", result.Refusal);
    }

    /// <summary>Every batch of a paint drag goes out with the drag's gesture, so the drag is one undo step.</summary>
    [Fact]
    public async Task APaintDragsBatchesCarryItsGesture()
    {
        BeatEditor editor = await OpenAsync();
        string gesture = editor.BeginStroke();

        await editor.SetLaneStepsAsync(BeatLaneId.From("bln_kick"), [1, 2], true, gesture);
        await editor.SetLaneStepsAsync(BeatLaneId.From("bln_kick"), [3], true, gesture);
        await editor.EndStrokeAsync(gesture);

        Assert.Equal(2, _hub.Sent.Count(sent => sent.Gesture == gesture));
    }

    /// <summary>A switch of steps and a gain are sent as absolute values, one command each.</summary>
    [Fact]
    public async Task ASwitchAndAGainAreOneCommandEach()
    {
        BeatEditor editor = await OpenAsync();

        await editor.SetLaneStepsAsync(BeatLaneId.From("bln_kick"), [4], false);
        await editor.SetLaneGainAsync(BeatLaneId.From("bln_kick"), 0.75);

        Assert.Equal(2, _hub.Sent.Count);
        Assert.Contains(
            _hub.Sent,
            sent => sent.Command.Contains("beat_lane_set_steps", StringComparison.Ordinal)
                && sent.Json.Contains("\"on\":false", StringComparison.Ordinal));
        Assert.Contains(_hub.Sent, sent => sent.Command.Contains("beat_lane_set_gain", StringComparison.Ordinal));
    }
}
