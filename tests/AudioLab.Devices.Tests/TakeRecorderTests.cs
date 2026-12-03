namespace AudioLab.Devices.Tests;

/// <summary>The take recorder on a fake device: what is kept, what is dropped and counted, its lifecycle, and its refusals (D29).</summary>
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
        Assert.Equal((long?)0L, take.StartFrame);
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
        Assert.Equal((long?)100L, take.StartFrame);
        Assert.Equal(input[100..], take.Samples);
    }

    /// <summary>Latency larger than one buffer is dropped across buffers, not only within the first.</summary>
    [Fact]
    public void LatencyLargerThanOneBufferIsDroppedAcrossBuffers()
    {
        FakeAudioDevice device = new(_mic);
        float[] input = Ramp(1000);
        TakeRecorder recorder = new(device, InputOptions(), maxFrames: 2000, latencyFrames: 300);
        recorder.Start();

        StreamOf(device).Feed(input);
        RecordedTake take = recorder.Stop();
        recorder.Dispose();

        Assert.Equal(700, take.Frames);
        Assert.Equal((long?)300L, take.StartFrame);
        Assert.Equal(input[300..], take.Samples);
    }

    /// <summary>A buffer the device delivers short is counted as lost and kept as silence, so the frames after it stay in place.</summary>
    [Fact]
    public void AShortBufferIsSilenceAndDoesNotShiftTheFramesAfterIt()
    {
        FakeAudioDevice device = new(_mic);
        float[] input = Ramp(512);
        TakeRecorder recorder = new(device, InputOptions(), maxFrames: 2000);
        recorder.Start();

        FakeAudioStream stream = StreamOf(device);
        stream.Feed(input.AsSpan(0, 256));
        stream.FeedShort(input.AsSpan(256, 100), frames: 256);
        stream.Feed(input.AsSpan(256));
        RecordedTake take = recorder.Stop();
        recorder.Dispose();

        Assert.Equal(768, take.Frames);
        Assert.Equal(input[..256], take.Samples[..256]);
        Assert.All(take.Samples[256..512], sample => Assert.Equal(0f, sample));
        Assert.Equal(input[256..512], take.Samples[512..768]);
        Assert.Equal(1L, take.Dropouts);
        Assert.False(take.Truncated);
    }

    /// <summary>A take that kept no frame has no start frame, so frame 0 is not mistaken for one.</summary>
    [Fact]
    public void AnEmptyTakeHasNoStartFrame()
    {
        FakeAudioDevice device = new(_mic);
        TakeRecorder recorder = new(device, InputOptions(), maxFrames: 100);
        recorder.Start();

        RecordedTake take = recorder.Stop();
        recorder.Dispose();

        Assert.Equal(0, take.Frames);
        Assert.Null(take.StartFrame);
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

    /// <summary>A truncated take is not a complete recording, so it cannot be turned into PCM for a clip.</summary>
    [Fact]
    public void ATruncatedTakeCannotBecomePcm()
    {
        FakeAudioDevice device = new(_mic);
        TakeRecorder recorder = new(device, InputOptions(), maxFrames: 100);
        recorder.Start();
        StreamOf(device).Feed(Ramp(200));
        RecordedTake take = recorder.Stop();
        recorder.Dispose();

        Assert.Throws<InvalidOperationException>(() => take.ToPcm());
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

    /// <summary>Input the device delivers before the start or after the stop is not recorded, even from a misbehaving device.</summary>
    [Fact]
    public void BuffersDeliveredWhileStoppedAreNotRecorded()
    {
        FakeAudioDevice device = new(_mic);
        TakeRecorder recorder = new(device, InputOptions(), maxFrames: 2000);

        StreamOf(device).DeliverWhileStopped(Ramp(100));
        recorder.Start();
        StreamOf(device).Feed(Ramp(100));
        RecordedTake take = recorder.Stop();
        StreamOf(device).DeliverWhileStopped(Ramp(100));
        recorder.Dispose();

        Assert.Equal(100, take.Frames);
    }

    /// <summary>Input the device delivers after the stop is not recorded: the stream does not call back.</summary>
    [Fact]
    public void NothingIsRecordedAfterStop()
    {
        FakeAudioDevice device = new(_mic);
        TakeRecorder recorder = new(device, InputOptions(), maxFrames: 2000);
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

    /// <summary>Disposing a running take stops the device, discards the samples, and a second dispose is harmless.</summary>
    [Fact]
    public void DisposingARunningTakeStopsTheDeviceAndDiscardsIt()
    {
        FakeAudioDevice device = new(_mic);
        TakeRecorder recorder = new(device, InputOptions(), maxFrames: 2000);
        recorder.Start();
        StreamOf(device).Feed(Ramp(100));

        recorder.Dispose();
        recorder.Dispose();

        Assert.False(StreamOf(device).IsRunning);
        Assert.Equal(1, StreamOf(device).StopCount);
        Assert.Throws<ObjectDisposedException>(() => recorder.Stop());
    }

    /// <summary>A take starts once: starting again is refused, and so is starting after it stopped.</summary>
    [Fact]
    public void AStartedTakeCannotStartAgainOrRestartAfterStop()
    {
        FakeAudioDevice device = new(_mic);
        TakeRecorder recorder = new(device, InputOptions(), maxFrames: 2000);
        recorder.Start();

        Assert.Throws<InvalidOperationException>(() => recorder.Start());
        recorder.Stop();

        Assert.Throws<InvalidOperationException>(() => recorder.Start());
        recorder.Dispose();
    }

    /// <summary>A take stops once, and only after it has started.</summary>
    [Fact]
    public void AStopNeedsAStartAndHappensOnce()
    {
        FakeAudioDevice device = new(_mic);
        TakeRecorder recorder = new(device, InputOptions(), maxFrames: 2000);

        Assert.Throws<InvalidOperationException>(() => recorder.Stop());
        recorder.Start();
        recorder.Stop();

        Assert.Throws<InvalidOperationException>(() => recorder.Stop());
        recorder.Dispose();
    }

    /// <summary>Start and Stop on a disposed recorder are refused.</summary>
    [Fact]
    public void StartAndStopAfterDisposeAreRefused()
    {
        FakeAudioDevice device = new(_mic);
        TakeRecorder recorder = new(device, InputOptions(), maxFrames: 2000);
        recorder.Dispose();

        Assert.Throws<ObjectDisposedException>(() => recorder.Start());
        Assert.Throws<ObjectDisposedException>(() => recorder.Stop());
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

    /// <summary>Missing arguments and impossible sizes are refused when the recorder is built.</summary>
    [Fact]
    public void BadArgumentsAreRefusedWhenBuilt()
    {
        FakeAudioDevice device = new(_mic);

        Assert.Throws<ArgumentNullException>(() => new TakeRecorder(null!, InputOptions(), maxFrames: 100));
        Assert.Throws<ArgumentNullException>(() => new TakeRecorder(device, null!, maxFrames: 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TakeRecorder(device, InputOptions(), maxFrames: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TakeRecorder(device, InputOptions(), maxFrames: 100, latencyFrames: -1));
    }

    private static FakeAudioStream StreamOf(FakeAudioDevice device) =>
        device.LastStream ?? throw new InvalidOperationException("The recorder did not open a stream.");

    private static float[] Ramp(int frames) => Enumerable.Range(0, frames).Select(i => i * 1e-4f).ToArray();
}
