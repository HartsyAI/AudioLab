using AudioLab.Audio;

namespace AudioLab.Devices;

/// <summary>What a device stream opens: its devices, the sharing mode, the rate, the buffer and the channels.</summary>
public sealed record AudioStreamOptions
{
    /// <summary>The most frames one buffer may hold.</summary>
    public const int MaxBufferFrames = 16384;

    /// <summary>The input device's id, or null when the stream has no input.</summary>
    public string? InputDeviceId { get; init; }

    /// <summary>The output device's id, or null when the stream has no output.</summary>
    public string? OutputDeviceId { get; init; }

    /// <summary>True for exclusive mode, which the device may refuse; false for shared mode.</summary>
    public bool Exclusive { get; init; }

    /// <summary>Samples per second on both sides of the stream.</summary>
    public required int SampleRate { get; init; }

    /// <summary>Frames in each buffer the device calls back with.</summary>
    public required int BufferFrames { get; init; }

    /// <summary>Input channels; 0 when the stream has no input.</summary>
    public int InputChannels { get; init; }

    /// <summary>Output channels; 0 when the stream has no output.</summary>
    public int OutputChannels { get; init; }

    /// <summary>Refuses a combination of devices, channels and sizes that no stream can open.</summary>
    /// <exception cref="ArgumentException">The stream has no device, or an input device without input channels or the reverse.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A rate, buffer or channel count is outside the engine's limits.</exception>
    public void Validate()
    {
        if (InputDeviceId is null && OutputDeviceId is null)
        {
            throw new ArgumentException("A stream needs an input or an output device.", nameof(InputDeviceId));
        }

        if ((InputDeviceId is null) != (InputChannels == 0))
        {
            throw new ArgumentException("An input device needs input channels, and input channels need an input device.", nameof(InputChannels));
        }

        if ((OutputDeviceId is null) != (OutputChannels == 0))
        {
            throw new ArgumentException("An output device needs output channels, and output channels need an output device.", nameof(OutputChannels));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(SampleRate, AudioFormat.MinSampleRate);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(SampleRate, AudioFormat.MaxSampleRate);
        ArgumentOutOfRangeException.ThrowIfLessThan(BufferFrames, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(BufferFrames, MaxBufferFrames);
        ArgumentOutOfRangeException.ThrowIfNegative(InputChannels);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(InputChannels, AudioFormat.MaxChannels);
        ArgumentOutOfRangeException.ThrowIfNegative(OutputChannels);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(OutputChannels, AudioFormat.MaxChannels);
    }
}
