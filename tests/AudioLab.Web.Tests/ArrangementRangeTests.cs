using AudioLab.Core.Commands;
using AudioLab.Core.Model;
using AudioLab.Core.Realtime;
using AudioLab.Web.Screens;
using AudioLab.Web.Services;
using AudioLab.Web.Session;

namespace AudioLab.Web.Tests;

/// <summary>A time selection identifies the intended tracks even when the view or the project changes.</summary>
public sealed class ArrangementRangeTests
{
    /// <summary>A backwards selection spanning a minute shows its bounds and elapsed time without changing edit precision.</summary>
    [Fact]
    public async Task SelectionCountersIncludeElapsedTimeAndDisappearWhenRowsChange()
    {
        Track first = Song.NewTrack("a");
        Track last = Song.NewTrack("b");
        ProjectDocument song = Song.Empty().With(first, last);
        ArrangementRange? range = ArrangementRange.Between(song, 1, 0, 61.1251, 59.75);
        using HttpClient http = new();
        Task<RenderedMarkup> Draw(ProjectDocument document) => RenderedMarkup.OfAsync<RangeBar>(new Dictionary<string, object?>
        {
            ["Document"] = document,
            ["Interval"] = range,
            ["Actions"] = SessionActions.ReadOnly("Reconnecting."),
        }, services => SessionServices.Add(services, http));

        RenderedMarkup shown = await Draw(song);
        Assert.Contains("Tracks 1–2", shown.Texts);
        Assert.Contains("0:00:59.750", shown.Texts);
        Assert.Contains("0:01:01.125", shown.Texts);
        Assert.Contains("0:00:01.375", shown.Texts);
        Assert.Contains("59.75–61.1251 s", shown.Values("title"));
        RenderedMarkup stale = await Draw(Song.Empty().With(last, first));
        Assert.DoesNotContain("Selection times", stale.Values("aria-label"));
        Assert.DoesNotContain("0:00:01.375", stale.Texts);
    }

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

    /// <summary>The preview counts only selected pairs and flags where the command will apply separate fades.</summary>
    [Fact]
    public void CrossfadeNeedsTwoFacingEdgesOnTheSameTrack()
    {
        Track first = Song.NewTrack("a", 64, Song.Audio("left", 0, 2), Song.Audio("right", 2, 3));
        Track second = Song.NewTrack("b", 64, Song.Audio("solo", 1, 4));
        Track third = Song.NewTrack("c", 64, Song.Audio("tail", 0, 2.25), Song.Audio("head", 2, 2));
        ProjectDocument song = Song.Empty().With(first, second, third);
        Assert.Equal((2, 1), ArrangementRange.Between(song, 0, 2, 1, 3)!.Crossfades(song));
        Assert.Equal((0, 0), ArrangementRange.Between(song, 1, 1, 1, 3)!.Crossfades(song));
        Assert.Equal((1, 0), ArrangementRange.Between(song, 2, 2, 1, 3)!.Crossfades(song));
    }

    /// <summary>Each operation sends the same track ids and bounds in one gesture, without expanding to the rest of the project.</summary>
    [Theory]
    [InlineData("split")]
    [InlineData("delete")]
    [InlineData("crossfade")]
    public async Task SendsOneCommandForTheSelectedRows(string operation)
    {
        FakeProjectHub hub = new() { Reply = new CommandReply(true, true, 1, [], []) };
        CommandRegistry registry = CoreCommands.CreateRegistry();
        await using LiveProject live = new(new FakeHubFactory(hub), new CommandSender(registry));
        await live.OpenAsync("song");
        SessionEditor editor = new(live);
        ProjectDocument song = Song.Empty().With(Song.NewTrack("a"), Song.WithMidi("b"), Song.NewTrack("c"));
        ArrangementRange range = Assert.IsType<ArrangementRange>(ArrangementRange.Between(song, 1, 0, 1.23, 4.56));
        EditResult result = operation switch
        {
            "split" => await editor.SplitRangeAsync(range),
            "crossfade" => await editor.CrossfadeRangeAsync(range),
            _ => await editor.DeleteRangeAsync(range),
        };
        Assert.True(result.Succeeded);
        (string name, string json, string? gesture) = Assert.Single(hub.Sent);
        Assert.NotNull(gesture);
        Command? command = registry.Parse(name, json).Command;
        ValueList<TrackId> tracks;
        if (operation == "crossfade")
        {
            CrossfadeRange sent = Assert.IsType<CrossfadeRange>(command);
            Assert.Equal((1.23, 4.56), (sent.Start, sent.End));
            tracks = sent.Tracks;
        }
        else if (operation == "split")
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
