namespace AudioLab.Devices;

/// <summary>Measures the round trip from the first output channel to the first input at 48 kHz without monitoring.</summary>
public sealed class LoopbackProbe
{
    /// <summary>The rate in frames per second for this measurement.</summary>
    public const int Rate = 48000;

    /// <summary>The total number of stereo frames to process, including warmup.</summary>
    public const int Duration = 4 * Rate;

    private const int Interval = Rate / 2;
    private const int Window = Rate / 10;
    private const int Count = 5;
    private const int Length = 256;
    private const float Level = 0.015625f;
    private readonly float[] _signal = new float[Length];
    private readonly float[] _capture = new float[Duration];
    private long _next;
    private bool _invalid;

    /// <summary>Prepares a reproducible, low-level bipolar burst before the audio thread starts.</summary>
    public LoopbackProbe()
    {
        Random generator = new(29);
        for (int i = 0; i < Length; i++)
        {
            _signal[i] = generator.Next(2) == 0 ? Level : -Level;
        }
    }

    /// <summary>Processes one stereo buffer. Silent outside the five short bursts.</summary>
    public void Process(ReadOnlySpan<float> input, Span<float> output, int frames, long firstFrame)
    {
        output.Clear();
        if (_invalid || firstFrame != _next || frames < 1 || frames > input.Length / 2 || frames > output.Length / 2)
        {
            _invalid = true;
            return;
        }

        _next += frames;
        for (int i = 0; i < frames && firstFrame + i < Duration; i++)
        {
            int frame = (int)firstFrame + i;
            float sample = input[2 * i];
            if (!float.IsFinite(sample) || Math.Abs(sample) >= 1)
            {
                _invalid = true;
                output.Clear();
                return;
            }

            _capture[frame] = sample;
            int offset = frame - Rate;
            if (offset >= 0 && offset < Count * Interval && offset % Interval < Length)
            {
                output[2 * i] = _signal[offset % Interval];
            }
        }
    }

    /// <summary>After stopping, returns the five measured delays or an empty array for an unreliable run.</summary>
    public int[] Delays(long dropouts)
    {
        if (_invalid || _next < Duration || dropouts != 0)
        {
            return [];
        }

        int[] delays = new int[Count];
        for (int i = 0; i < Count; i++)
        {
            delays[i] = Match(Rate + (i * Interval));
            if (delays[i] <= 0)
            {
                return [];
            }
        }

        return delays;
    }

    private int Match(int start)
    {
        double best = 0.5;
        int match = -1;
        for (int lag = 0; lag < Window; lag++)
        {
            double dot = 0;
            double energy = 0;
            for (int i = 0; i < Length; i++)
            {
                float value = _capture[start + lag + i];
                dot += _signal[i] * value;
                energy += value * value;
            }

            if (energy < 1e-6)
            {
                continue;
            }

            double correlation = Math.Abs(dot) / Math.Sqrt(energy * Length * Level * Level);
            if (correlation > best)
            {
                best = correlation;
                match = lag;
            }
        }

        return match;
    }
}
