using AudioLab.Audio.Live;
using AudioLab.Core.Playback;
using static AudioLab.Audio.Tests.Support.RingHarness;

namespace AudioLab.Audio.Tests;

/// <summary>Plays ten minutes of audio through the ring with a seeded worker and transport, and reads the dropout counter. No device, no clock.</summary>
public sealed class PlaybackStressTests
{
    private const int Seed = 20261203;
    private const int RunQuanta = 10 * 60 * Rate / Quantum;
    private const int TransportOdds = 4000;
    private const int LateOdds = 40;
    private const int MaxLateQuanta = 8;
    private const int OutageAt = 20000;

    // A stall of this many quanta drains the ring, which holds sixteen, so it is a dropout.
    private const int OutageQuanta = 40;

    private readonly record struct Run(long Events, long Missed, int Playing, int Late);

    [Fact]
    public async Task TenMinutesOfPlaybackWithAWorkerThatIsLateNowAndThenDropsNothing()
    {
        Run run = await RunAsync(stress: true);

        Assert.Equal(0, run.Events);
        Assert.Equal(0, run.Missed);
        // The run must exercise both the transport and a late worker, or the zero above proves nothing.
        Assert.True(run.Playing > RunQuanta / 2, $"playing for {run.Playing} of {RunQuanta} quanta");
        Assert.True(run.Late > 0);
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
                // A stall is always followed by a tick the worker answers, so the credits it owes never pile up past two.
                workerRuns = false;
                stalled = random.Next(MaxLateQuanta);
            }
            answered = workerRuns;
            if (!workerRuns)
            {
                late++;
            }
            if (host.Engine.State == TransportState.Playing)
            {
                playing++;
            }
            Tick(host, model, workerRuns);
        }

        return new Run(model.Events, model.Missed, playing, late);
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
