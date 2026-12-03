using AudioLab.Audio;

namespace AudioLab.Devices.Tests;

/// <summary>A stream whose buffers the test feeds one call at a time, cut into the stream's buffer size.</summary>
internal sealed class FakeAudioStream : IAudioStream
{
    private readonly AudioStreamOptions _options;
    private readonly AudioProcessCallback _callback;
    private readonly float[] _output;
    private long _nextFrame;

    /// <summary>Creates a stopped stream that calls <paramref name="callback"/> with buffers of the options' size.</summary>
    /// <param name="options">The options the device was opened with.</param>
    /// <param name="callback">The callback the recorder passed in.</param>
    public FakeAudioStream(AudioStreamOptions options, AudioProcessCallback callback)
    {
        _options = options;
        _callback = callback;
        _output = new float[options.BufferFrames * Math.Max(1, options.OutputChannels)];
    }

    /// <summary>Whether the stream is running and delivering buffers.</summary>
    public bool IsRunning { get; private set; }

    /// <summary>How many times the stream was stopped, by Stop or by Dispose while running.</summary>
    public int StopCount { get; private set; }

    public long Callbacks { get; private set; }

    public long Dropouts { get; private set; }

    /// <summary>The largest absolute output sample the callback left in any buffer; 0 means the output stayed silent.</summary>
    public float OutputPeak { get; private set; }

    public void Start() => IsRunning = true;

    public void Stop()
    {
        if (IsRunning)
        {
            StopCount++;
        }

        IsRunning = false;
    }

    public void Dispose() => Stop();

    /// <summary>Delivers input to the callback in buffers of the stream's size; does nothing while the stream is stopped.</summary>
    /// <param name="input">Interleaved input with the stream's input channel count.</param>
    public void Feed(ReadOnlySpan<float> input)
    {
        if (IsRunning)
        {
            Deliver(input);
        }
    }

    /// <summary>Delivers input as a misbehaving device would, even while the stream is stopped.</summary>
    /// <param name="input">Interleaved input with the stream's input channel count.</param>
    public void DeliverWhileStopped(ReadOnlySpan<float> input) => Deliver(input);

    /// <summary>Reports one late or lost buffer, as the device would.</summary>
    public void ReportDropout() => Dropouts++;

    /// <summary>Delivers one buffer that claims <paramref name="frames"/> frames but carries fewer input samples, as a device does when it runs short.</summary>
    /// <param name="input">The samples the device actually delivered, with fewer than <paramref name="frames"/> frames of them.</param>
    /// <param name="frames">The frames the device says the buffer holds.</param>
    public void FeedShort(ReadOnlySpan<float> input, int frames)
    {
        if (IsRunning)
        {
            Emit(input, frames);
        }
    }

    private void Deliver(ReadOnlySpan<float> input)
    {
        int channels = _options.InputChannels;
        int total = input.Length / channels;
        for (int offset = 0; offset < total; offset += _options.BufferFrames)
        {
            int frames = Math.Min(_options.BufferFrames, total - offset);
            Emit(input.Slice(offset * channels, frames * channels), frames);
        }
    }

    private void Emit(ReadOnlySpan<float> input, int frames)
    {
        Span<float> output = _output.AsSpan(0, frames * Math.Max(1, _options.OutputChannels));
        output.Fill(1f);
        _callback(input, output, frames, _nextFrame);
        _nextFrame += frames;
        Callbacks++;
        OutputPeak = Math.Max(OutputPeak, Peak(output));
    }

    private static float Peak(ReadOnlySpan<float> samples)
    {
        float peak = 0;
        foreach (float sample in samples)
        {
            peak = Math.Max(peak, Math.Abs(sample));
        }

        return peak;
    }
}
