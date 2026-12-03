namespace AudioLab.Devices.Tests;

/// <summary>The take recorder on a fake device: what is kept, what is dropped and counted, and what the callback may not do (D29).</summary>
public sealed class TakeRecorderTests
{
    private const int Rate = 8000;

    private static readonly AudioDeviceInfo _mic = new("mic", "Mic", 2, 0);

    private static readonly AudioDeviceInfo _speakers = new("spk", "Speakers", 0, 2);

    private static AudioStreamOptions InputOptions(int bufferFrames = 256) => new()
    {
        InputDeviceId = "mic",
        SampleRate = Rate,
        BufferFrames = bufferFrames,
        InputChannels = 1,
    };

    /// <summary>Every input frame comes back in order, across the buffers the device cuts it into.</summary>
    [Fact]
    public void RecordsEveryInputFrameInOrderAcrossBuffers()
    {
        FakeAudioDevice device = new(_mic);
        float[] input = Ramp(1000);
        TakeRecorder recorder = new(device, InputOptions(), maxFrames: 2000);
        recorder.Start();

        StreamOf(device).Feed(input);
        RecordedTake take = recorder.Stop();
        recorder.Dispose();

        Assert.Equal(input, take.Samples);
        Assert.Equal(1000, take.Frames);
        Assert.Equal(4L, StreamOf(device).Callbacks);
        Assert.Equal(0L, take.StartFrame);
        Assert.False(take.Truncated);
    }

    /// <summary>Latency compensation drops the first frames and moves the take's start to match.</summary>
    [Fact]
    public void LatencyCompensationDropsTheFirstFramesAndStartsLater()
    {
        FakeAudioDevice device = new(_mic);
        float[] input = Ramp(1000);
        TakeRecorder recorder = new(device, InputOptions(), maxFrames: 2000, latencyFrames: 100);
        recorder.Start();

        StreamOf(device).Feed(input);
        RecordedTake take = recorder.Stop();
        recorder.Dispose();

        Assert.Equal(900, take.Frames);
        Assert.Equal(100L, take.StartFrame);
        Assert.Equal(input[100..], take.Samples);
    }

    /// <summary>A full take keeps its first frames, counts the rest as overflow and says it is truncated.</summary>
    [Fact]
    public void OverflowKeepsTheFirstFramesAndCountsTheRest()
    {
        FakeAudioDevice device = new(_mic);
        float[] input = Ramp(1000);
        TakeRecorder recorder = new(device, InputOptions(), maxFrames: 600);
        recorder.Start();

        StreamOf(device).Feed(input);
        RecordedTake take = recorder.Stop();
        recorder.Dispose();

        Assert.Equal(600, take.Frames);
        Assert.Equal(400L, take.OverflowFrames);
        Assert.True(take.Truncated);
        Assert.Equal(input[..600], take.Samples);
    }

    /// <summary>The late or lost buffers the device reports are kept with the take.</summary>
    [Fact]
    public void DropoutsTheDeviceReportsAreKeptWithTheTake()
    {
        FakeAudioDevice device = new(_mic);
        TakeRecorder recorder = new(device, InputOptions(), maxFrames: 100);
        recorder.Start();

        StreamOf(device).ReportDropout();
        StreamOf(device).ReportDropout();
        RecordedTake take = recorder.Stop();
        recorder.Dispose();

        Assert.Equal(2L, take.Dropouts);
    }

    /// <summary>The output side of the stream is left silent, since monitoring is a later step.</summary>
    [Fact]
    public void TheOutputStaysSilentWhileRecording()
    {
        FakeAudioDevice device = new(_mic, _speakers);
        AudioStreamOptions options = InputOptions() with { OutputDeviceId = "spk", OutputChannels = 2 };
        TakeRecorder recorder = new(device, options, maxFrames: 2000);
        recorder.Start();

        StreamOf(device).Feed(Ramp(1000));
        recorder.Stop();
        recorder.Dispose();

        Assert.Equal(0f, StreamOf(device).OutputPeak);
    }

    /// <summary>Input fed before the start or after the stop is not recorded.</summary>
    [Fact]
    public void NothingIsRecordedBeforeStartOrAfterStop()
    {
        FakeAudioDevice device = new(_mic);
        TakeRecorder recorder = new(device, InputOptions(), maxFrames: 2000);

        StreamOf(device).Feed(Ramp(100));
        recorder.Start();
        StreamOf(device).Feed(Ramp(100));
        RecordedTake take = recorder.Stop();
        StreamOf(device).Feed(Ramp(100));
        recorder.Dispose();

        Assert.Equal(100, take.Frames);
        Assert.Equal(1L, StreamOf(device).Callbacks);
    }

    /// <summary>The device's callback allocates no managed memory once the take is open (the real-time rules).</summary>
    [Fact]
    public void TheCallbackAllocatesNothing()
    {
        FakeAudioDevice device = new(_mic);
        float[] input = Ramp(256 * 64);
        TakeRecorder recorder = new(device, InputOptions(), maxFrames: (256 * 64) + 1);
        recorder.Start();
        StreamOf(device).Feed(input.AsSpan(0, 256));

        long before = GC.GetAllocatedBytesForCurrentThread();
        StreamOf(device).Feed(input);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        recorder.Stop();
        recorder.Dispose();
        Assert.Equal(0L, allocated);
    }

    /// <summary>A take records an input, so a stream with only an output is refused.</summary>
    [Fact]
    public void ATakeNeedsAnInputDevice()
    {
        FakeAudioDevice device = new(_mic, _speakers);
        AudioStreamOptions output = new()
        {
            OutputDeviceId = "spk",
            OutputChannels = 2,
            SampleRate = Rate,
            BufferFrames = 256,
        };

        Assert.Throws<ArgumentException>(() => new TakeRecorder(device, output, maxFrames: 100));
    }

    private static FakeAudioStream StreamOf(FakeAudioDevice device) =>
        device.LastStream ?? throw new InvalidOperationException("The recorder did not open a stream.");

    private static float[] Ramp(int frames) => Enumerable.Range(0, frames).Select(i => i * 1e-4f).ToArray();
}
