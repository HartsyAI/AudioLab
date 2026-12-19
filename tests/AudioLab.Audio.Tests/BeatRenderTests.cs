using AudioLab.Audio.Instruments;
using AudioLab.Audio.Tests.Support;
using AudioLab.Core.Model;

namespace AudioLab.Audio.Tests;

public sealed class BeatRenderTests
{
    private const int Rate = 8000;

    private static BeatLane Pad(string id, double gain, params bool[] steps) => new()
    {
        Id = BeatLaneId.From($"bln_{id}"),
        Media = MediaId.From(id),
        Name = id,
        Gain = gain,
        Steps = [.. steps],
    };

    private static ProjectDocument Song(double swing, params BeatLane[] lanes) =>
        TestProject.Create() with
        {
            Bpm = 120,
            BeatPattern = new BeatPattern { Steps = lanes[0].Steps.Count, Swing = swing, Lanes = [.. lanes] },
        };

    private static RenderedAudio Render(BeatRender beat, MemoryMedia media, int block = 256, double start = 0) =>
        OfflineRenderer.Render(beat.Document, media, new OfflineOptions
        {
            Sources = beat.Sources,
            SampleRate = Rate,
            Start = start,
            End = beat.EndSeconds,
            IncludeTail = false,
            BlockFrames = block,
        });

    [Fact]
    public void DestinationTempoLocksEachRepeatAndTheTailIsNotPartOfTheLoop()
    {
        ProjectDocument song = Song(0.5, Pad("kick", 0.5, true, true, false, false)) with
        {
            TempoMap = [new TempoChange(TempoChangeId.From("tc1"), 8, 60), new TempoChange(TempoChangeId.From("tc2"), 8.5, 150)],
            MasterVolume = 0,
        };
        BeatRender beat = Assert.IsType<BeatRender>(BeatRender.Prepare(song, 8, 2));
        Assert.Equal(60, beat.Bpm);
        Assert.Equal(1, beat.LoopSeconds);
        Assert.Equal(3, beat.EndSeconds);
        Assert.Empty(song.Tracks);
        MemoryMedia media = new MemoryMedia().Add("kick", new PcmAudio(Rate, [[0.5f], [-0.25f]]));
        RenderedAudio result = Render(beat, media);
        Assert.Equal(Rate * 3, result.Frames);
        int[] hits = [0, 3000, 8000, 11000];
        Assert.Equal(hits, Enumerable.Range(0, result.Frames).Where(i => result.Left[i] != 0));
        foreach (int hit in hits)
        {
            Assert.Equal(0.25f, result.Left[hit], 6);
            Assert.Equal(-0.125f, result.Right[hit], 6);
        }
    }

    [Fact]
    public void FullSwingCanStackTwoHitsAndASeekPreservesOverlappingTails()
    {
        BeatRender beat = BeatRender.Prepare(Song(1, Pad("kick", 0.5, true, true, true, false)), 0, 4)!;
        MemoryMedia media = new MemoryMedia().Add("kick", Signals.Constant(0.5f, 0.375, Rate, 1));
        RenderedAudio result = Render(beat, media);
        Assert.Equal(0.25f, result.Left[1999], 6);
        Assert.Equal(0.75f, result.Left[2000], 6);
        Assert.Equal(0.5f, result.Left[3000], 6);
        Assert.Equal(result.Left, result.Right);
        Assert.Equal(result.Left, Render(beat, media, 127).Left);
        Assert.Equal(result.Left[2200..], Render(beat, media, 64, 0.275).Left);
    }

    [Fact]
    public void AnEmptyPadIsSilentButAnAssignedMissingFileFailsPreparationOfThePlan()
    {
        BeatLane lane = Pad("gone", 1, false, false, false, false);
        Assert.Null(BeatRender.Prepare(Song(0, lane), 0));
        lane = lane with { Steps = [true, false, false, false] };
        Assert.Null(BeatRender.Prepare(Song(0, lane with { Media = null }), 0));
        BeatRender beat = BeatRender.Prepare(Song(0, lane), 0)!;
        Assert.Throws<MissingMediaException>(() => Render(beat, new MemoryMedia()));
        RenderedAudio result = Render(beat, new MemoryMedia().Add("gone", Signals.Constant(0.25f, 0.01, Rate)));
        Assert.Equal(0.25f, result.Left[0], 6);
        Assert.Equal(0, result.Left[80]);
    }

    [Fact]
    public void DensePlaybackAndRepeatedSeeksDoNotAllocateAfterPreparation()
    {
        BeatLane[] lanes = [.. Enumerable.Range(0, 12).Select(i => Pad($"k{i}", 0.125, [.. Enumerable.Repeat(true, 16)]))];
        MemoryMedia media = new();
        for (int i = 0; i < lanes.Length; i++)
        {
            media.Add($"k{i}", Signals.Constant(0.025f, 0.75, Rate));
        }
        BeatRender beat = BeatRender.Prepare(Song(0.25, lanes), 0, 8)!;
        RenderPlan plan = RenderPlan.Create(beat.Document, media, new PlanOptions { Sources = beat.Sources, SampleRate = Rate });
        MixerGraph graph = new(plan);
        float[] left = new float[128];
        float[] right = new float[128];
        Assert.True(AllocationProbe.SettlesAtZero(() =>
        {
            graph.Seek(24000);
            graph.Render(left, right);
        }));
        Assert.True(left[0] > 0);
    }

    [Fact]
    public void NonIntegralStepLengthsDoNotDriftAcrossEightPasses()
    {
        ProjectDocument song = Song(0, Pad("kick", 1, true, false, false)) with { Bpm = 137 };
        BeatRender beat = BeatRender.Prepare(song, 0, 8)!;
        RenderedAudio result = Render(beat, new MemoryMedia().Add("kick", new PcmAudio(Rate, [[0.25f]])));
        int[] expected = [.. Enumerable.Range(0, 8).Select(i => (int)Math.Round(i * 45.0 * Rate / 137))];
        Assert.Equal(expected, Enumerable.Range(0, result.Frames).Where(i => result.Left[i] != 0));
    }

    [Fact]
    public void AHitAtTheEndOfFullSwingRingsIntoThePrintedTail()
    {
        BeatRender beat = BeatRender.Prepare(Song(1, Pad("bell", 1, false, true)), 0)!;
        RenderedAudio result = Render(beat, new MemoryMedia().Add("bell", Signals.Constant(0.125f, 1.5, Rate)));
        Assert.Equal(0, result.Left[1999]);
        Assert.Equal(0.125f, result.Left[2000], 6);
        Assert.Equal(0.125f, result.Left[^1], 6);
        Assert.Equal(10000, result.Frames);
    }
}
