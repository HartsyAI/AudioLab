using AudioLab.Audio;

namespace AudioLab.Devices.Tests;

/// <summary>A stream whose buffers the test feeds one call at a time, cut into the stream's buffer size.</summary>
internal sealed class FakeAudioStream : IAudioStream
{
    private readonly AudioStreamOptions _options;
    private readonly AudioProcessCallback _callback;
    private readonly float[] _output;
    private bool _running;
    private long _nextFrame;

    public FakeAudioStream(AudioStreamOptions options, AudioProcessCallback callback)
    {
        _options = options;
        _callback = callback;
        _output = new float[options.BufferFrames * Math.Max(1, options.OutputChannels)];
    }

    public long Callbacks { get; private set; }

    public long Dropouts { get; private set; }

    /// <summary>The largest absolute output sample the callback left in any buffer; 0 means the output stayed silent.</summary>
    public float OutputPeak { get; private set; }

    public void Start() => _running = true;

    public void Stop() => _running = false;

    public void Dispose() => _running = false;

    /// <summary>Delivers input to the callback in buffers of the stream's size; does nothing while the stream is stopped.</summary>
    /// <param name="input">Interleaved input with the stream's input channel count.</param>
    public void Feed(ReadOnlySpan<float> input)
    {
        if (!_running)
        {
            return;
        }

        int channels = _options.InputChannels;
        int total = input.Length / channels;
        for (int offset = 0; offset < total; offset += _options.BufferFrames)
        {
            int frames = Math.Min(_options.BufferFrames, total - offset);
            Span<float> output = _output.AsSpan(0, frames * Math.Max(1, _options.OutputChannels));
            output.Fill(1f);
            _callback(input.Slice(offset * channels, frames * channels), output, frames, _nextFrame);
            _nextFrame += frames;
            Callbacks++;
            OutputPeak = Math.Max(OutputPeak, Peak(output));
        }
    }

    /// <summary>Reports one late or lost buffer, as the device would.</summary>
    public void ReportDropout() => Dropouts++;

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
