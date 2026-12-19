using System.Buffers;

namespace AudioLab.Audio.Wav;

/// <summary>Estimates the pulse of a selected WAV excerpt from repeated increases in energy across all channels.</summary>
public static class TempoDetector
{
    /// <summary>Bound the work of an estimate even for a multi-hour recording.</summary>
    public const int MaxSeconds = 60;

    private const int HopsPerSecond = 200;
    private const int FramesPerRead = 8192;

    /// <summary>Reads at most the first minute of the requested source interval. Returns null for an inconclusive estimate.</summary>
    public static async Task<double?> EstimateAsync(Stream source, double offset, double length, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        WavHeader format = WavReader.Read(source);
        if (!double.IsFinite(offset) || !double.IsFinite(length) || offset >= format.Duration)
        {
            return null;
        }
        long first = (long)Math.Ceiling(offset * format.SampleRate);
        long last = Math.Min(format.Frames, (long)Math.Floor((offset + Math.Min(length, MaxSeconds)) * format.SampleRate));
        long frames = last - first;
        if (frames < 2L * format.SampleRate)
        {
            return null;
        }
        int hops = (int)(frames * HopsPerSecond / format.SampleRate);
        double[] energy = new double[hops + 1];
        byte[] bytes = ArrayPool<byte>.Shared.Rent(FramesPerRead * format.BlockAlign);
        float[] samples = ArrayPool<float>.Shared.Rent(FramesPerRead * format.Channels);
        try
        {
            source.Position = format.DataOffset + first * format.BlockAlign;
            for (long done = 0; done < frames; done += FramesPerRead)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = (int)Math.Min(FramesPerRead, frames - done);
                int size = count * format.BlockAlign;
                await source.ReadExactlyAsync(bytes.AsMemory(0, size), cancellationToken);
                WavSamples.ToFloat(bytes.AsSpan(0, size), format.Encoding, samples);
                for (int frame = 0; frame < count; frame++)
                {
                    double sum = 0;
                    for (int channel = 0; channel < format.Channels; channel++)
                    {
                        double sample = samples[frame * format.Channels + channel];
                        sum += sample * sample;
                    }
                    energy[(done + frame) * HopsPerSecond / format.SampleRate] += sum;
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(bytes);
            ArrayPool<float>.Shared.Return(samples);
        }
        return Pulse(energy, hops, format.SampleRate, cancellationToken);
    }

    private static double? Pulse(double[] energy, int hops, int sampleRate, CancellationToken cancellationToken)
    {
        // A 50 ms window spans a full cycle even at 20 Hz. Keep the 5 ms step for timing the attacks.
        const int Window = HopsPerSecond / 20;
        double[] attacks = new double[hops];
        double previous = 0;
        double total = 0;
        for (int i = 0; i < hops; i++)
        {
            int start = Math.Max(0, i + 1 - Window);
            double sum = 0;
            for (int j = start; j <= i; j++)
            {
                sum += energy[j];
            }
            // At 44.1 kHz successive bins alternate in size. Use the exact frame count.
            long from = ((long)start * sampleRate + HopsPerSecond - 1) / HopsPerSecond;
            long to = ((long)(i + 1) * sampleRate + HopsPerSecond - 1) / HopsPerSecond;
            double level = Math.Sqrt(sum / (to - from));
            // Small changes in the energy of a steady tone can repeat at an apparent musical tempo.
            double rise = level > previous * 1.15 ? level - previous : 0;
            previous = level;
            attacks[i] = rise;
            total += rise * rise;
        }
        if (total < 1e-10)
        {
            return null;
        }
        // Allow one bin of timing jitter. Score against all attacks so a multiple with fewer matches loses to the beat.
        int best = 0;
        double score = 0.25 * total;
        for (int lag = 60; lag <= HopsPerSecond; lag++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            double match = 0;
            int hits = 0;
            for (int i = lag; i < hops; i++)
            {
                int j = i - lag;
                double adjacent = attacks[j + 1] + (j > 0 ? attacks[j - 1] : 0);
                double product = attacks[i] * (attacks[j] + 0.5 * adjacent);
                match += product;
                if (product > 0.001 * total)
                {
                    hits++;
                }
            }
            if (hits >= 2 && match > score)
            {
                score = match;
                best = lag;
            }
        }
        return best == 0 ? null : Math.Round(60.0 * HopsPerSecond / best, 1);
    }
}
