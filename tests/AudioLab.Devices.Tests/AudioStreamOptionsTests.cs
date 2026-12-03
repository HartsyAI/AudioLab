namespace AudioLab.Devices.Tests;

/// <summary>The stream options refuse what no stream can open, and pass the streams that can be opened.</summary>
public sealed class AudioStreamOptionsTests
{
    /// <summary>A stream with neither an input nor an output device is refused.</summary>
    [Fact]
    public void AStreamWithoutAnyDeviceIsRefused()
    {
        AudioStreamOptions options = new() { SampleRate = 48000, BufferFrames = 256 };

        Assert.Throws<ArgumentException>(() => options.Validate());
    }

    /// <summary>An input device with no input channels is refused.</summary>
    [Fact]
    public void AnInputDeviceNeedsInputChannels()
    {
        AudioStreamOptions options = new() { InputDeviceId = "mic", SampleRate = 48000, BufferFrames = 256 };

        Assert.Throws<ArgumentException>(() => options.Validate());
    }

    /// <summary>An output device with no output channels is refused.</summary>
    [Fact]
    public void AnOutputDeviceNeedsOutputChannels()
    {
        AudioStreamOptions options = new() { OutputDeviceId = "spk", SampleRate = 48000, BufferFrames = 256 };

        Assert.Throws<ArgumentException>(() => options.Validate());
    }

    /// <summary>Output channels without an output device are refused.</summary>
    [Fact]
    public void OutputChannelsNeedAnOutputDevice()
    {
        AudioStreamOptions options = new() { InputDeviceId = "mic", InputChannels = 1, OutputChannels = 2, SampleRate = 48000, BufferFrames = 256 };

        Assert.Throws<ArgumentException>(() => options.Validate());
    }

    /// <summary>A sample rate below the engine's minimum is refused.</summary>
    [Fact]
    public void ASampleRateBelowTheEnginesMinimumIsRefused()
    {
        AudioStreamOptions options = new() { InputDeviceId = "mic", InputChannels = 1, SampleRate = 100, BufferFrames = 256 };

        Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }

    /// <summary>A sample rate above the engine's maximum is refused.</summary>
    [Fact]
    public void ASampleRateAboveTheEnginesMaximumIsRefused()
    {
        AudioStreamOptions options = new() { InputDeviceId = "mic", InputChannels = 1, SampleRate = 400000, BufferFrames = 256 };

        Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }

    /// <summary>A buffer of no frames is refused.</summary>
    [Fact]
    public void AnEmptyBufferIsRefused()
    {
        AudioStreamOptions options = new() { InputDeviceId = "mic", InputChannels = 1, SampleRate = 48000, BufferFrames = 0 };

        Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }

    /// <summary>A buffer above the maximum is refused.</summary>
    [Fact]
    public void ABufferAboveTheMaximumIsRefused()
    {
        AudioStreamOptions options = new()
        {
            InputDeviceId = "mic",
            InputChannels = 1,
            SampleRate = 48000,
            BufferFrames = AudioStreamOptions.MaxBufferFrames + 1,
        };

        Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }

    /// <summary>An input with more channels than the engine carries is refused.</summary>
    [Fact]
    public void TooManyInputChannelsAreRefused()
    {
        AudioStreamOptions options = new() { InputDeviceId = "mic", InputChannels = 9, SampleRate = 48000, BufferFrames = 256 };

        Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }

    /// <summary>An input-only stream passes validation.</summary>
    [Fact]
    public void AnInputOnlyStreamPasses()
    {
        AudioStreamOptions options = new() { InputDeviceId = "mic", InputChannels = 1, SampleRate = 48000, BufferFrames = 256 };

        options.Validate();
    }

    /// <summary>An output-only stream passes validation.</summary>
    [Fact]
    public void AnOutputOnlyStreamPasses()
    {
        AudioStreamOptions options = new() { OutputDeviceId = "spk", OutputChannels = 2, SampleRate = 48000, BufferFrames = 256 };

        options.Validate();
    }

    /// <summary>A full-duplex stream passes validation.</summary>
    [Fact]
    public void AFullDuplexStreamPasses()
    {
        AudioStreamOptions options = new()
        {
            InputDeviceId = "mic",
            InputChannels = 1,
            OutputDeviceId = "spk",
            OutputChannels = 2,
            SampleRate = 48000,
            BufferFrames = 256,
        };

        options.Validate();
    }
}
