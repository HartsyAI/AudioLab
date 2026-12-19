using AudioLab.Audio;
using AudioLab.Core.Model;

namespace AudioLab.Devices;

/// <summary>One latency-compensated take and the track inputs selected when the recorder opened.</summary>
public sealed class ArmedTake
{
    private readonly IReadOnlyDictionary<TrackId, TrackInput> _inputs;

    internal ArmedTake(RecordedTake take, IReadOnlyDictionary<TrackId, TrackInput> inputs)
    {
        Take = take;
        _inputs = inputs;
    }

    /// <summary>The shared capture, including the first kept device frame, dropouts and any overflow.</summary>
    public RecordedTake Take { get; }

    /// <summary>Routes the entire take to the armed audio tracks. Tracks sharing an input share immutable PCM.</summary>
    public IReadOnlyDictionary<TrackId, PcmAudio> Route() => Route(0, Take.Frames);

    /// <summary>Routes a punch interval in kept frames, after latency compensation. Every track receives the same interval.</summary>
    public IReadOnlyDictionary<TrackId, PcmAudio> Route(int firstFrame, int frameCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(firstFrame);
        ArgumentOutOfRangeException.ThrowIfLessThan(frameCount, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(frameCount, Take.Frames);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(firstFrame, Take.Frames - frameCount);
        float[][] channels = Take.Split(firstFrame, frameCount);
        int rate = Take.Format.SampleRate;
        PcmAudio? mono = null;
        PcmAudio? stereo = null;
        PcmAudio?[] single = new PcmAudio[channels.Length];
        Dictionary<TrackId, PcmAudio> outputs = [];
        foreach ((TrackId id, TrackInput input) in _inputs)
        {
            if (input.Channels == InputChannelMode.Single)
            {
                int index = input.Channel!.Value - 1;
                outputs.Add(id, single[index] ??= new PcmAudio(rate, [channels[index]]));
            }
            else if (input.Channels == InputChannelMode.Stereo)
            {
                outputs.Add(id, stereo ??= new PcmAudio(rate, [channels[0], channels[1]]));
            }
            else
            {
                outputs.Add(id, mono ??= new PcmAudio(rate, [Downmix(channels)]));
            }
        }
        return outputs;
    }

    private static float[] Downmix(float[][] channels)
    {
        if (channels.Length == 1)
        {
            return channels[0];
        }
        float[] mix = new float[channels[0].Length];
        for (int frame = 0; frame < mix.Length; frame++)
        {
            double sum = 0;
            foreach (float[] channel in channels)
            {
                sum += channel[frame];
            }
            mix[frame] = (float)(sum / channels.Length);
        }
        return mix;
    }
}
