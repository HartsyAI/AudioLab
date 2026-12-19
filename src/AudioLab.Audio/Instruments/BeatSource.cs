namespace AudioLab.Audio.Instruments;

/// <summary>Mixes one-shot pad hits by absolute position, including overlapping hits and seeks into their tails.</summary>
internal sealed class BeatSource(BeatSource.Part[] parts, double pass, long repeats) : ITrackSource
{
    internal readonly record struct Part(PcmAudio Sample, float Gain, double[] Starts);

    /// <inheritdoc />
    public bool IsMono => false;

    /// <inheritdoc />
    public double TailSeconds => 1;

    /// <inheritdoc />
    public void Reset()
    {
        // Absolute frame positions need no voice state.
    }

    /// <inheritdoc />
    public void Render(long startFrame, Span<float> left, Span<float> right)
    {
        foreach (Part part in parts)
        {
            PcmAudio sample = part.Sample;
            ReadOnlySpan<float> first = sample.Channel(0);
            ReadOnlySpan<float> second = sample.Channel(sample.ChannelCount > 1 ? 1 : 0);
            // Count back only as far as this sample can still sound. Include the boundary for a fully swung last step.
            int rate = sample.SampleRate;
            long earliest = Math.Max(0, (long)Math.Floor((startFrame - sample.Frames - 1) / (rate * pass)));
            for (long repeat = earliest; repeat < repeats && RenderPlan.Frames(repeat * pass, rate) < startFrame + left.Length; repeat++)
            {
                foreach (double start in part.Starts)
                {
                    long offset = RenderPlan.Frames(repeat * pass + start, rate) - startFrame;
                    if (offset >= left.Length)
                    {
                        break;
                    }
                    if (offset <= -sample.Frames)
                    {
                        continue;
                    }
                    int target = (int)Math.Max(0, offset);
                    int source = (int)Math.Max(0, -offset);
                    int count = Math.Min(left.Length - target, sample.Frames - source);
                    for (int i = 0; i < count; i++)
                    {
                        left[target + i] += first[source + i] * part.Gain;
                        right[target + i] += second[source + i] * part.Gain;
                    }
                }
            }
        }
    }
}
