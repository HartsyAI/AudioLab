namespace AudioLab.Audio.Instruments;

/// <summary>Mixes one-shot pad hits by absolute position, including overlapping hits and seeks into their tails.</summary>
internal sealed class BeatSource(BeatSource.Part[] parts) : ITrackSource
{
    internal readonly record struct Part(PcmAudio Sample, float Gain, long[] Starts);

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
            int from = FirstAfter(part.Starts, startFrame - sample.Frames);
            for (int hit = from; hit < part.Starts.Length; hit++)
            {
                long offset = part.Starts[hit] - startFrame;
                if (offset >= left.Length)
                {
                    break;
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

    private static int FirstAfter(long[] hits, long time)
    {
        int low = 0;
        int high = hits.Length;
        while (low < high)
        {
            int mid = low + (high - low) / 2;
            if (hits[mid] <= time)
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }
        return low;
    }
}
