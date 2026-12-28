using AudioLab.Audio;
using AudioLab.Audio.Live;

namespace AudioLab.Devices;

/// <summary>Renders the cue and backing on the input callback's clock without feeding the input to the output.</summary>
internal sealed class RecordingPlayback
{
    private readonly LiveEngine _engine;
    private readonly float[] _left;
    private readonly float[] _right;

    /// <summary>Compiles the backing and computes the lead from the live engine's actual count-in length.</summary>
    internal RecordingPlayback(AudioStreamOptions options, RecordingCue cue)
    {
        if (options.OutputChannels != 2)
        {
            throw new ArgumentException("Recording with backing needs a stereo output.", nameof(options));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(cue.PunchFrame);
        ArgumentOutOfRangeException.ThrowIfNegative(cue.PreRollFrames);
        ArgumentOutOfRangeException.ThrowIfGreaterThan((long)cue.PreRollFrames, cue.PunchFrame);
        ArgumentOutOfRangeException.ThrowIfNegative(cue.CountInBars);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(cue.CountInBars, 2);
        int rate = options.SampleRate;
        _left = new float[options.BufferFrames];
        _right = new float[options.BufferFrames];
        RenderPlan plan = RenderPlan.Create(cue.Document, cue.Media, new PlanOptions { SampleRate = rate });
        _engine = new LiveEngine(rate, options.BufferFrames);
        _engine.Install(plan, 0, new ClickGenerator(cue.Document, rate));
        _engine.SetClick(cue.Document.Metronome);
        _engine.Seek(cue.PunchFrame - cue.PreRollFrames);
        _engine.Play(cue.CountInBars);
        LeadFrames = checked((int)(cue.PunchFrame - _engine.OutputPosition));
    }

    /// <summary>Input frames before the punch, excluding hardware latency.</summary>
    internal int LeadFrames { get; }

    /// <summary>Interleaves stereo playback, splitting a long device buffer at the engine's chunk limit.</summary>
    internal void Render(Span<float> output, int frames)
    {
        for (int start = 0; start < frames;)
        {
            int count = Math.Min(_left.Length, frames - start);
            _engine.Render(_left.AsSpan(0, count), _right.AsSpan(0, count));
            for (int i = 0; i < count && ((start + i) * 2) + 1 < output.Length; i++)
            {
                output[(start + i) * 2] = _left[i];
                output[((start + i) * 2) + 1] = _right[i];
            }

            start += count;
        }
    }
}
