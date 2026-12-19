using AudioLab.Audio;

namespace AudioLab.Devices;

/// <summary>A take as the device delivered it: interleaved float samples, where they start in the stream, and what was lost.</summary>
/// <remarks>The recorder keeps no reference to <paramref name="Samples"/> once the take is returned; the caller owns the array.</remarks>
/// <param name="Format">The take's sample rate and channel count.</param>
/// <param name="Samples">The interleaved samples, one group of channels per frame.</param>
/// <param name="StartFrame">The stream frame of the first kept sample, after latency compensation; null when no frame was kept.</param>
/// <param name="Dropouts">The late, lost or short buffers while the take was open, as the device reported them and the recorder counted them.</param>
/// <param name="OverflowFrames">The frames the take had no room for; they were dropped, and the take is truncated.</param>
public sealed record RecordedTake(AudioFormat Format, float[] Samples, long? StartFrame, long Dropouts, long OverflowFrames)
{
    /// <summary>How many frames the take holds.</summary>
    public int Frames => Samples.Length / Format.Channels;

    /// <summary>True when the take ran out of room and dropped the rest of its input.</summary>
    public bool Truncated => OverflowFrames > 0;

    /// <summary>The take as the engine plays it: one array per channel, so a media source can serve it to a clip.</summary>
    /// <remarks>A truncated take is not a complete recording and may not be placed as a clip (D119), so this refuses it.</remarks>
    /// <exception cref="InvalidOperationException">The take is truncated.</exception>
    public PcmAudio ToPcm() => new(Format.SampleRate, Split(0, Frames));

    internal float[][] Split(int firstFrame, int frames)
    {
        if (Truncated)
        {
            throw new InvalidOperationException("A truncated take may not be placed as a clip.");
        }

        int channels = Format.Channels;
        float[][] perChannel = new float[channels][];
        for (int channel = 0; channel < channels; channel++)
        {
            float[] samples = new float[frames];
            for (int frame = 0; frame < frames; frame++)
            {
                samples[frame] = Samples[((firstFrame + frame) * channels) + channel];
            }

            perChannel[channel] = samples;
        }

        return perChannel;
    }
}
