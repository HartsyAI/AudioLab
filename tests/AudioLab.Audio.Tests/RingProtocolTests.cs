using AudioLab.Audio.Live;
using static AudioLab.Audio.Tests.Support.RingHarness;

namespace AudioLab.Audio.Tests;

public sealed class RingProtocolTests
{
    [Fact]
    public async Task AWorkerThatKeepsUpFeedsTheRingThroughEveryTransportChangeWithoutADropoutOrAnOverflow()
    {
        LiveHost host = await HostWithPlanAsync();
        PlaybackRing model = Started(host);

        Dictionary<int, Action> changes = new()
        {
            [40] = () => Play(host, model),
            [140] = () => host.Seek(3),
            [200] = () => Pause(host, model),
            [260] = () => Play(host, model),
            [330] = () => Stop(host, model),
        };

        for (int tick = 0; tick < 400; tick++)
        {
            if (changes.TryGetValue(tick, out Action? change))
            {
                change();
            }
            Tick(host, model, workerRuns: true);
        }

        Assert.True(model.Primed);
        Assert.Equal(0, model.Events);
        Assert.Equal(0, model.Missed);
        Assert.Equal(0, model.Credits);
        Assert.InRange(model.Fill, (Slots - 1) * Chunk, Slots * Chunk);
    }

    [Fact]
    public async Task SilenceTheEngineChoseIsNotADropoutEvenWhenTheWorkerStalls()
    {
        LiveHost host = await HostWithPlanAsync();
        PlaybackRing model = Started(host);

        for (int tick = 0; tick < 100; tick++)
        {
            Tick(host, model, workerRuns: false);
        }

        Assert.Equal(0, model.Events);
        Assert.Equal(0, model.Missed);
    }

    [Fact]
    public async Task AStallWhilePlayingIsOneEventAndCountsTheFramesOfSilence()
    {
        LiveHost host = await HostWithPlanAsync();
        PlaybackRing model = Started(host);
        Play(host, model);
        for (int tick = 0; tick < 50; tick++)
        {
            Tick(host, model, workerRuns: true);
        }

        for (int tick = 0; tick < 40; tick++)
        {
            Tick(host, model, workerRuns: false);
        }
        for (int tick = 0; tick < 50; tick++)
        {
            Tick(host, model, workerRuns: true);
        }

        Assert.Equal(1, model.Events);
        Assert.True(model.Missed > 0);
        Assert.Equal(0, model.Fill % Quantum);
    }

    [Fact]
    public async Task ARingThatFitsTheBudgetRidesOutAStallShorterThanItHolds()
    {
        LiveHost host = await HostWithPlanAsync();
        PlaybackRing model = Started(host);
        Play(host, model);
        for (int tick = 0; tick < 50; tick++)
        {
            Tick(host, model, workerRuns: true);
        }

        // Four chunks are 16 quanta; the ring is never below three, so a stall of 8 quanta leaves audio in it.
        for (int tick = 0; tick < 8; tick++)
        {
            Tick(host, model, workerRuns: false);
        }
        for (int tick = 0; tick < 50; tick++)
        {
            Tick(host, model, workerRuns: true);
        }

        Assert.Equal(0, model.Events);
    }

    [Fact]
    public async Task ThePositionTheWorkletReportsFollowsThePlayheadThroughASeekAndReadsAtMostAChunkPastALoopEnd()
    {
        LiveHost host = await HostWithPlanAsync();
        PlaybackRing model = Started(host);
        host.SetLoop(true, 1, 2);
        host.Seek(1.5);
        Play(host, model);
        List<double> seen = [];

        for (int tick = 0; tick < 400; tick++)
        {
            Tick(host, model, workerRuns: true);
            seen.Add(model.Position);
        }

        Assert.Contains(seen, position => position >= 1.9 * Rate && position < 2 * Rate);
        // The chunk that holds the wrap is tagged with its first frame, so its tail reads up to a chunk past the loop end; the page folds it back.
        Assert.All(seen.Skip(60), position => Assert.InRange(position, 1 * Rate, (2 * Rate) + Chunk));
    }

    [Fact]
    public async Task AStalledStartAfterPlayIsCountedOnceTheSilenceQueuedBeforeItIsGone()
    {
        LiveHost host = await HostWithPlanAsync();
        PlaybackRing model = Started(host);
        Play(host, model);

        // The ring holds four chunks of silence rendered while stopped, so the first sixteen quanta are silence the listener is not due; then the ring is dry.
        for (int tick = 0; tick < 30; tick++)
        {
            Tick(host, model, workerRuns: false);
        }

        Assert.Equal(1, model.Events);
        Assert.Equal((30 - 16) * Quantum, model.Missed);
    }

    [Fact]
    public async Task AChunkThatDoesNotFitIsDroppedAndCounted()
    {
        LiveHost host = await HostWithPlanAsync();
        PlaybackRing model = Started(host);
        int fill = model.Fill;

        model.Push((byte[])host.RenderChunk().Clone());

        Assert.Equal(fill, model.Fill);
        Assert.Equal(1, model.Overflows);
    }
}
