using AudioLab.Core.Model;
using AudioLab.Web.Session;

namespace AudioLab.Web.Tests;

/// <summary>How the lyric strip follows the arrangement's audible takes and the transport.</summary>
public sealed class LyricTimelineTests
{
    private static AudioClip Vocal(string id, double start, params LyricWord[] words) => Song.Audio(id, start, 8) with
    {
        Meta = new ClipMeta { Lyrics = new ClipLyrics { Text = "voice", Words = new ValueList<LyricWord>(words) } },
    };

    private static LyricTimeline Build(params AudioClip[] clips) => new(Song.Empty() with { Tracks = [Song.NewTrack("voice", 64, clips)] });

    /// <summary>The word midpoint chooses a take, and muting the covering clip reveals the original words.</summary>
    [Fact]
    public void CoveredWordsFollowTheMixersLayerRule()
    {
        AudioClip voice = Vocal("voice", 1, new("early", 0, 1), new("hidden", 1, 2), new("late", 2, 3));
        AudioClip cover = Song.Audio("cover", 2, 1);
        Assert.Equal("early late", Build(voice, cover).At(1).Current?.Preview);
        Assert.Equal("early hidden late", Build(voice, cover with { Muted = true }).At(1).Current?.Preview);
        Assert.False(Build(voice with { Muted = true }).HasLines);
        Assert.False(Build(voice, Song.Audio("whole", 1, 8)).HasLines);
    }

    /// <summary>A shorter take can interrupt a line without hiding its later words or holding over their onset.</summary>
    [Fact]
    public void TheOriginalLineReturnsAfterACoveringTake()
    {
        AudioClip voice = Vocal("voice", 0, new("first", 0, 2, 0), new("last", 8, 10, 0)) with { Duration = 10 };
        AudioClip cover = Vocal("cover", 3, new LyricWord("cover", 0, 1, 0)) with { Duration = 1 };
        LyricTimeline timeline = Build(voice, cover);
        Assert.Equal("first last", timeline.At(1).Current?.Preview);
        Assert.Equal("cover", timeline.At(3).Current?.Preview);
        LyricTimeline.Cue returning = Assert.IsType<LyricTimeline.Cue>(timeline.At(3).Next);
        Assert.Equal(4, returning.Start);
        Assert.Equal("Seek to first last at 0:00:04.000", returning.SeekName);
        Assert.Equal("first last", timeline.At(8).Current?.Preview);
        Assert.Equal("first last", timeline.At(4).Current?.Preview);
        Assert.Null(timeline.At(8).Next);
        Assert.Null(timeline.At(12).Current);
    }

    /// <summary>Nested lines return in order before the next verse, except for one that ended under a longer take.</summary>
    [Fact]
    public void NestedLinesResumeBeforeANewVerse()
    {
        Track Voice(string id, double start, double duration) =>
            Song.NewTrack(id, 64, Vocal(id, start, new LyricWord(id, 0, duration, 0)));
        LyricTimeline timeline = new(Song.Empty() with
        {
            Tracks = [Voice("long", 0, 8), Voice("middle", 1, 5), Voice("covered", 2, 1.5), Voice("short", 3, 1), Voice("verse", 11, 2)],
        });
        Assert.Equal("short", timeline.At(3.1).Current?.Preview);
        Assert.Equal("middle", timeline.At(3.1).Next?.Line.Preview);
        Assert.Equal("middle", timeline.At(4.1).Current?.Preview);
        Assert.Equal("long", timeline.At(6).Current?.Preview);
        Assert.Null(timeline.At(10).Current);
        Assert.Equal("verse", timeline.At(10).Next?.Line.Preview);
    }

    /// <summary>Line numbers belong to individual clips. A long gap shows the next line without extending the last word.</summary>
    [Fact]
    public void LinesHaveSeparateIdentityAndTheHoldExpiresBetweenThem()
    {
        AudioClip first = Vocal("a", 1, new LyricWord("start", 0, 1, 0));
        AudioClip second = Vocal("b", 10, new LyricWord("end", 1, 2, 0));
        LyricTimeline timeline = Build(second, first);
        Assert.Null(timeline.At(0).Current);
        Assert.Equal("start", timeline.At(0).Next?.Line.Preview);
        Assert.Equal("start", timeline.At(3.5).Current?.Preview);
        Assert.Null(timeline.At(3.51).Current);
        Assert.Equal("end", timeline.At(3.51).Next?.Line.Preview);
        Assert.Equal("end", timeline.At(11).Current?.Preview);
        Assert.Null(timeline.At(11).Next);
        Assert.Null(timeline.At(14).Current);
    }

    /// <summary>A muted track or a solo on another track hides words together with the sound.</summary>
    [Fact]
    public void TheStripFollowsTrackMuteAndSolo()
    {
        Track track = Song.NewTrack("voice", 64, Vocal("take", 1, new LyricWord("hello", 0, 1)));
        Track other = Song.NewTrack("band") with { Soloed = true };
        Assert.False(new LyricTimeline(Song.Empty() with { Tracks = [track with { Muted = true }] }).HasLines);
        Assert.False(new LyricTimeline(Song.Empty() with { Tracks = [track, other] }).HasLines);
        Assert.True(new LyricTimeline(Song.Empty() with { Tracks = [track with { Soloed = true }, other] }).HasLines);
    }

    /// <summary>A gap on a long line leaves the most recent word in view without marking it active.</summary>
    [Fact]
    public void TheWindowDoesNotJumpBackToTheFirstWordDuringAPause()
    {
        LyricWord[] words = [.. Enumerable.Range(0, 12).Select(i => new LyricWord("la", i, i + 0.5))];
        Assert.Equal(10, LyricsTiming.LastStarted(words, 10.75));
        Assert.Null(LyricsTiming.WordAt(words, 10.75));
        Assert.Null(LyricsTiming.LastStarted(words, -1));
    }

    /// <summary>The strip and file export share the same rule for the edges of a trimmed clip and for uncertain words.</summary>
    [Fact]
    public void WordSeekPositionsUseProjectSeconds()
    {
        AudioClip voice = Vocal("a", 15, new("left", 1, 3, 0), new("guess", 3, 4, 0, true), new("right", 4, 6, 1));
        LyricTimeline timeline = Build(voice with { Offset = 2, TrimEnd = 3 });
        (LyricTimeline.Line? current, LyricTimeline.Cue? next) = timeline.At(15);
        Assert.Equal(new LyricWord("left", 15, 16, 0), Assert.Single(current!.Words));
        Assert.Equal(new LyricWord("right", 17, 18, 1), Assert.Single(next!.Line.Words));
    }
}
