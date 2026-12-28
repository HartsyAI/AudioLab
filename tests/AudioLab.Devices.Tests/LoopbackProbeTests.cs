namespace AudioLab.Devices.Tests;

/// <summary>Checks the latency measurement against a stereo cable simulated entirely in memory.</summary>
public sealed class LoopbackProbeTests
{
    /// <summary>Detects polarity inversion and delays on either side of the twelve millisecond target.</summary>
    [Theory]
    [InlineData(165)]
    [InlineData(576)]
    [InlineData(577)]
    [InlineData(1056)]
    public void ReturnsThePhysicalDelayInFrames(int delay)
    {
        LoopbackProbe probe = Simulate(delay);
        Assert.Equal(Enumerable.Repeat(delay, 5), probe.Delays(0));
        Assert.Empty(probe.Delays(1));
    }

    /// <summary>An absent cable, unrelated noise and an interrupted stream cannot pass as low latency.</summary>
    [Fact]
    public void RejectsMissingOrUnreliableReturns()
    {
        Assert.Empty(Simulate(0).Delays(0));
        Assert.Empty(Simulate(-1).Delays(0));
        LoopbackProbe interrupted = Simulate(256);
        interrupted.Process([], [], 1, 0);
        Assert.Empty(interrupted.Delays(0));
    }

    private static LoopbackProbe Simulate(int delay)
    {
        LoopbackProbe probe = new();
        float[] input = new float[256];
        float[] output = new float[256];
        float[] cable = new float[LoopbackProbe.Duration + Math.Max(delay, 0)];
        Random noise = new(17);
        for (int first = 0; first < LoopbackProbe.Duration; first += 128)
        {
            for (int i = 0; i < 128; i++)
            {
                input[2 * i] = delay < 0 ? noise.NextSingle() - 0.5f : cable[first + i];
            }

            probe.Process(input, output, 128, first);
            for (int i = 0; i < 128; i++)
            {
                if (delay > 0)
                {
                    cable[first + i + delay] = -0.25f * output[2 * i];
                }

                Assert.Equal(0f, output[(2 * i) + 1]);
            }
        }

        return probe;
    }
}
