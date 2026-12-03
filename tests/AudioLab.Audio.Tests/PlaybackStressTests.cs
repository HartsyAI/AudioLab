using AudioLab.Audio.Live;
using AudioLab.Core.Playback;
using static AudioLab.Audio.Tests.Support.RingHarness;

namespace AudioLab.Audio.Tests;

/// <summary>Plays ten minutes of model time (quanta counted, not wall time) through the ring with a seeded worker and transport.</summary>
public sealed class PlaybackStressTests
{
    private const int Seed = 20261203;
    private const int RunQuanta = 10 * 60 * Rate / Quantum;
    private const int TransportOdds = 4000;
    private const int LateOdds = 40;

    // The longest stall a full ring rides out: it holds this many quanta and one more, and the worker answers after the quantum it is due in.
    private const int Margin = (Slots * Chunk / Quantum) - 1;
    private const int OutageAt = 20000;

    // A stall of this many quanta drains the ring, which holds sixteen, so it is a dropout.
    private const int OutageQuanta = 40;

    private readonly record struct Run(long Events, long Missed, long Overflows, int Playing, int Late, int LongestStall);

    [Fact]
    public async Task TenMinutesOfPlaybackWithAWorkerThatIsLateNowAndThenDropsNothing()
    {
        Run run = await RunAsync(stress: true);

        Assert.Equal(0, run.Events);
        Assert.Equal(0, run.Missed);
        Assert.Equal(0, run.Overflows);
        // The run must exercise the transport and a worker late by the whole margin, or the zeros above prove nothing.
        Assert.True(run.Playing > RunQuanta / 2, $"playing for {run.Playing} of {RunQuanta} quanta");
        Assert.True(run.Late > 0);
        Assert.Equal(Margin, run.LongestStall);
    }

    [Fact]
    public async Task TheSameRunWithOneOutageCountsOneDropout()
    {
        Run run = await RunAsync(stress: false);

        Assert.Equal(1, run.Events);
        // The ring holds sixteen quanta, so it runs dry in the first sixteen of the forty. The worker answers after the quantum it is due in, so
        // the first answered tick is still dry: twenty-five quanta of silence in all.
        Assert.Equal(25 * Quantum, run.Missed);
    }

    // The stress run moves the transport and stalls the worker at random; the control plays on and stalls the worker once, for an outage.
    private static async Task<Run> RunAsync(bool stress)
    {
        LiveHost host = await HostWithPlanAsync();
        PlaybackRing model = Started(host);
        host.SetLoop(true, 0, 15);
        Play(host, model);
        Random random = new(Seed);
        int playing = 0;
        int late = 0;
        int stalled = 0;
        int stall = 0;
        int longestStall = 0;
        bool answered = true;

        for (int tick = 0; tick < RunQuanta; tick++)
        {
            if (stress && random.Next(TransportOdds) == 0)
            {
                Transport(host, model, random);
            }

            bool workerRuns = true;
            if (!stress && tick == OutageAt)
            {
                stalled = OutageQuanta;
            }
            if (stalled > 0)
            {
                workerRuns = false;
                stalled--;
            }
            else if (stress && answered && random.Next(LateOdds) == 0)
            {
                // A stall lasts up to what the ring holds now, less the quantum the worker answers after: the margin when the ring is full,
                // less when part of a chunk has been played. A stall is always followed by a tick the worker answers.
                workerRuns = false;
                stalled = random.Next((model.Fill / Quantum) - 1);
            }
            answered = workerRuns;
            if (!workerRuns)
            {
                late++;
                stall++;
                longestStall = Math.Max(longestStall, stall);
            }
            else
            {
                stall = 0;
            }
            if (host.Engine.State == TransportState.Playing)
            {
                playing++;
            }
            Tick(host, model, workerRuns);
        }

        return new Run(model.Events, model.Missed, model.Overflows, playing, late, longestStall);
    }

    private static void Transport(LiveHost host, PlaybackRing model, Random random)
    {
        int action = random.Next(4);
        if (action == 0)
        {
            Play(host, model);
        }
        else if (action == 1)
        {
            Pause(host, model);
        }
        else if (action == 2)
        {
            Stop(host, model);
        }
        else
        {
            host.Seek(random.NextDouble() * 20);
        }
    }
}
