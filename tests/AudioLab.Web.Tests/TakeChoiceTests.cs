using AudioLab.Core.Commands;
using AudioLab.Core.Model;
using AudioLab.Core.Realtime;
using AudioLab.Web.Services;
using AudioLab.Web.Session;

namespace AudioLab.Web.Tests;

/// <summary>The take menu and command stay scoped to the selected rows and time.</summary>
public sealed class TakeChoiceTests
{
    /// <summary>Hidden takes are reachable by layer number even when their names match.</summary>
    [Fact]
    public void FrontFirstOnSelectedTracksWithMutedChoicesDisabled()
    {
        AudioClip back = Song.Audio("back", 0, 4);
        AudioClip front = Song.Audio("front", 1, 4) with { Name = back.Name };
        Track track = Song.NewTrack("b", 64, back, front, Song.Audio("mute", 1, 2) with { Muted = true }, Song.Audio("outside", 3, 5));
        ProjectDocument song = Song.Empty().With(Song.NewTrack("a", 64, Song.Audio("other", 1, 4)), track);
        ArrangementRange range = Assert.IsType<ArrangementRange>(ArrangementRange.Between(song, 1, 1, 1, 3));
        IReadOnlyList<TakeChoice> choices = TakeChoice.InRange(song, range);
        Assert.Equal(["mute", "front", "back"], choices.Select(choice => choice.Item.Id));
        Assert.True(choices[0].Item.Disabled);
        Assert.False(choices[1].Item.Disabled);
        Assert.NotEqual(choices[1].Item.Label, choices[2].Item.Label);
        Assert.Empty(TakeChoice.InRange(song.With(song.Tracks[0]), range));
    }

    /// <summary>The command names the exact track and take even for a multi-track selection.</summary>
    [Fact]
    public async Task UseTakeSendsOneCommandForTheChosenTrack()
    {
        FakeProjectHub hub = new() { Reply = new CommandReply(true, true, 1, [], []) };
        CommandRegistry registry = CoreCommands.CreateRegistry();
        await using LiveProject live = new(new FakeHubFactory(hub), new CommandSender(registry));
        await live.OpenAsync("song");
        SessionEditor editor = new(live);
        AudioClip take = Song.Audio("take", 1, 4);
        Track track = Song.NewTrack("b", 64, take);
        ProjectDocument song = Song.Empty().With(Song.NewTrack("a"), track);
        ArrangementRange range = Assert.IsType<ArrangementRange>(ArrangementRange.Between(song, 0, 1, 2, 3));
        EditResult result = await editor.UseTakeAsync(track.Id, take.Id, range);
        Assert.True(result.Succeeded);
        (string name, string json, string? gesture) = Assert.Single(hub.Sent);
        Assert.NotNull(gesture);
        UseTake sent = Assert.IsType<UseTake>(registry.Parse(name, json).Command);
        Assert.Equal((track.Id, take.Id, 2.0, 3.0), (sent.Track, sent.Clip, sent.Start, sent.End));
    }
}
