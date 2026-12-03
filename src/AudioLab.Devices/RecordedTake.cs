using AudioLab.Audio;

namespace AudioLab.Devices;

/// <summary>A take as the device delivered it: interleaved float samples, where they start in the stream, and what was lost.</summary>
/// <param name="Format">The take's sample rate and channel count.</param>
/// <param name="Samples">The interleaved samples, one group of channels per frame.</param>
/// <param name="StartFrame">The stream frame of the first kept sample, after any latency compensation.</param>
/// <param name="Dropouts">The late or lost buffers the device reported while the take was open.</param>
/// <param name="OverflowFrames">The frames the take had no room for; they were dropped, and the take is truncated.</param>
public sealed record RecordedTake(AudioFormat Format, float[] Samples, long StartFrame, long Dropouts, long OverflowFrames)
{
    /// <summary>How many frames the take holds.</summary>
    public int Frames => Samples.Length / Format.Channels;

    /// <summary>True when the take ran out of room and dropped the rest of its input.</summary>
    public bool Truncated => OverflowFrames > 0;

    /// <summary>The take as the engine plays it: one array per channel, so a media source can serve it to a clip.</summary>
    public PcmAudio ToPcm()
    {
        int channels = Format.Channels;
        int frames = Frames;
        float[][] perChannel = new float[channels][];
        for (int channel = 0; channel < channels; channel++)
        {
            float[] samples = new float[frames];
            for (int frame = 0; frame < frames; frame++)
            {
                samples[frame] = Samples[(frame * channels) + channel];
            }

            perChannel[channel] = samples;
        }

        return new PcmAudio(Format.SampleRate, perChannel);
    }
}
