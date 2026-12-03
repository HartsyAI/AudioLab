namespace AudioLab.Devices.Tests;

/// <summary>The stream options refuse what no stream can open, and pass a valid stream.</summary>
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

    /// <summary>A sample rate outside the engine's limits is refused.</summary>
    [Fact]
    public void ASampleRateOutsideTheEnginesLimitsIsRefused()
    {
        AudioStreamOptions options = new() { InputDeviceId = "mic", InputChannels = 1, SampleRate = 100, BufferFrames = 256 };

        Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }

    /// <summary>A complete input stream passes validation.</summary>
    [Fact]
    public void AValidStreamPasses()
    {
        AudioStreamOptions options = new() { InputDeviceId = "mic", InputChannels = 1, SampleRate = 48000, BufferFrames = 256 };

        options.Validate();
    }
}
