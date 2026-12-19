using AudioLab.Core.Commands;
using AudioLab.Core.Model;
using AudioLab.Core.Realtime;
using AudioLab.Web.Services;
using AudioLab.Web.Session;

namespace AudioLab.Web.Tests;

/// <summary>A time selection identifies the intended tracks even when the view or the project changes.</summary>
public sealed class ArrangementRangeTests
{
    /// <summary>Reverse drags select in project order. Reordering within the selection invalidates it.</summary>
    [Fact]
    public void ReverseDragFollowsOnlyItsOriginalTracks()
    {
        Track first = Song.NewTrack("a");
        Track second = Song.WithMidi("b");
        Track third = Song.NewTrack("c");
        ProjectDocument song = Song.Empty().With(first, second, third);
        ArrangementRange range = Assert.IsType<ArrangementRange>(ArrangementRange.Between(song, 2, 1, 4, 1.5));
        Assert.Equal(1.5, range.Start);
        Assert.Equal(4, range.End);
        Assert.Equal(1, range.FirstRow(song));
        Assert.Equal(0, range.FirstRow(song.With(second, third, first)));
        Assert.Null(range.FirstRow(song.With(first, third, second)));
        Assert.Null(range.FirstRow(song.With(second, first, third)));
        Assert.Null(range.FirstRow(song.With(first, second)));
    }

    /// <summary>Splitting needs a cut inside a selected audio clip. MIDI and clips on other rows do not count.</summary>
    [Fact]
    public void SplitIsAvailableOnlyForACutTheCommandWillMake()
    {
        Track first = Song.NewTrack("a", 64, Song.Audio("x", 1, 2));
        Track second = Song.WithMidi("b", Song.Midi("y", 0, 4));
        ProjectDocument song = Song.Empty().With(first, second);
        Assert.False(ArrangementRange.Between(song, 1, 1, 2, 3)!.CanSplitAudio(song));
        Assert.False(ArrangementRange.Between(song, 0, 1, 1, 3)!.CanSplitAudio(song));
        Assert.True(ArrangementRange.Between(song, 0, 1, 1, 2)!.CanSplitAudio(song));
        Assert.True(ArrangementRange.Between(song, 0, 1, 2, 4)!.CanSplitAudio(song));
    }

    /// <summary>A click, invalid times, and a range shorter than the Core split margin cannot be committed.</summary>
    [Theory]
    [InlineData(2, 2)]
    [InlineData(-1, 2)]
    [InlineData(0, double.NaN)]
    [InlineData(0, double.PositiveInfinity)]
    [InlineData(4, 4.0009)]
    public void InvalidIntervalsCannotBeSelected(double from, double to)
    {
        ProjectDocument song = Song.Empty().With(Song.NewTrack("t"));
        Assert.Null(ArrangementRange.Between(song, 0, 0, from, to));
        Assert.NotNull(ArrangementRange.Between(song, 0, 0, 4, 4.001));
    }

    /// <summary>Each operation sends the same track ids and bounds in one gesture, without expanding to the rest of the project.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SendsOneCommandForTheSelectedRows(bool split)
    {
        FakeProjectHub hub = new() { Reply = new CommandReply(true, true, 1, [], []) };
        CommandRegistry registry = CoreCommands.CreateRegistry();
        await using LiveProject live = new(new FakeHubFactory(hub), new CommandSender(registry));
        await live.OpenAsync("song");
        SessionEditor editor = new(live);
        ProjectDocument song = Song.Empty().With(Song.NewTrack("a"), Song.WithMidi("b"), Song.NewTrack("c"));
        ArrangementRange range = Assert.IsType<ArrangementRange>(ArrangementRange.Between(song, 1, 0, 1.23, 4.56));
        EditResult result = split ? await editor.SplitRangeAsync(range) : await editor.DeleteRangeAsync(range);
        Assert.True(result.Succeeded);
        (string name, string json, string? gesture) = Assert.Single(hub.Sent);
        Assert.NotNull(gesture);
        Command? command = registry.Parse(name, json).Command;
        ValueList<TrackId> tracks;
        if (split)
        {
            SplitAtRange sent = Assert.IsType<SplitAtRange>(command);
            Assert.Equal((1.23, 4.56), (sent.Start, sent.End));
            tracks = sent.Tracks;
        }
        else
        {
            DeleteRange sent = Assert.IsType<DeleteRange>(command);
            Assert.Equal((1.23, 4.56), (sent.Start, sent.End));
            tracks = sent.Tracks;
        }
        Assert.Equal([song.Tracks[0].Id, song.Tracks[1].Id], tracks.ToArray());
    }
}
