using System.Buffers.Binary;

namespace AudioLab.Audio.Wav;

/// <summary>Reads a pitch-preserving tempo change of one source interval as a float WAV. The caller owns the seekable input.</summary>
/// <remarks>Waveform similarity overlap-add. A single timing decision for all channels preserves stereo phase.
/// The nominal source position follows the output clock, so local alignment errors never accumulate.</remarks>
public sealed class TempoStretchStream : Stream
{
    private readonly Stream _source;
    private readonly WavHeader _format;
    private readonly int _hop;
    private readonly int _radius;
    private readonly double _rate;
    private readonly long _frames;
    private readonly byte[] _encoded;
    private readonly float[] _window;
    private readonly float[] _tail;
    private readonly byte[] _block;
    private readonly byte[] _header;
    private long _generated;
    private long _position;
    private int _remaining;
    private int _next;

    /// <summary>Renders only whole frames inside the selection. Rate is target BPM divided by source BPM, from 0.25 to 4.</summary>
    public TempoStretchStream(Stream source, double offset, double length, double rate)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!double.IsFinite(rate) || rate is < 0.25 or > 4)
        {
            throw new WavFormatException("Tempo changes must be between a quarter and four times the original tempo.");
        }
        _source = source;
        _format = WavExcerpt.Interval(source, offset, length);
        _rate = rate;
        _frames = Math.Max(1, (long)Math.Round(_format.Frames / rate));
        int channels = _format.Channels;
        if (_frames * channels * sizeof(float) + 58 > WavReader.MaxFileBytes)
        {
            throw new WavFormatException("The tempo change would exceed the WAV file size limit.");
        }
        _header = WavStreamWriter.BuildHeader(_format.SampleRate, channels, sizeof(float), _frames, true);
        // A 40 ms grain with 50% overlap. Short selections use smaller grains and still never read beyond the cut.
        _hop = (int)Math.Max(1, Math.Min(_format.SampleRate / 50, _format.Frames / 4));
        _radius = _hop / 2;
        int capacity = 2 * (_hop + _radius);
        _encoded = new byte[capacity * _format.BlockAlign];
        _window = new float[capacity * channels];
        _tail = new float[_hop * channels];
        _block = new byte[_tail.Length * sizeof(float)];
    }

    /// <inheritdoc />
    public override long Length => _header.Length + _frames * _format.Channels * sizeof(float);

    /// <inheritdoc />
    public override long Position
    {
        get => _position;
        set => throw new NotSupportedException();
    }

    /// <inheritdoc />
    public override bool CanRead => true;

    /// <inheritdoc />
    public override bool CanSeek => false;

    /// <inheritdoc />
    public override bool CanWrite => false;

    /// <inheritdoc />
    public override void Flush()
    {
    }

    /// <inheritdoc />
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    /// <inheritdoc />
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc />
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <inheritdoc />
    public override int Read(byte[] buffer, int offset, int count)
    {
        Span<byte> destination = buffer.AsSpan(offset, count);
        if (NeedsBlock(destination.Length))
        {
            (int bytes, int center) = PositionInput();
            _source.ReadExactly(_encoded.AsSpan(0, bytes));
            Render(bytes, center);
        }
        return Copy(destination);
    }

    /// <inheritdoc />
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (NeedsBlock(buffer.Length))
        {
            (int bytes, int center) = PositionInput();
            await _source.ReadExactlyAsync(_encoded.AsMemory(0, bytes), cancellationToken).ConfigureAwait(false);
            Render(bytes, center);
        }
        return Copy(buffer.Span);
    }

    private bool NeedsBlock(int count) => count > 0 && _position >= _header.Length && _remaining == 0 && _generated < _frames;

    private int Copy(Span<byte> destination)
    {
        if (_position < _header.Length)
        {
            int part = Math.Min(destination.Length, _header.Length - (int)_position);
            _header.AsSpan((int)_position, part).CopyTo(destination);
            _position += part;
            return part;
        }
        int count = Math.Min(destination.Length, _remaining);
        _block.AsSpan(_next, count).CopyTo(destination);
        _position += count;
        _next += count;
        _remaining -= count;
        return count;
    }

    private (int Bytes, int Center) PositionInput()
    {
        long needed = Math.Min(2 * _hop, _frames - _generated);
        long last = Math.Max(0, _format.Frames - needed);
        long center = Math.Min(last, (long)Math.Round(_generated * _rate));
        long start = Math.Max(0, center - _radius);
        long end = Math.Min(_format.Frames, center + _radius + 2 * _hop);
        _source.Position = _format.DataOffset + start * _format.BlockAlign;
        return ((int)(end - start) * _format.BlockAlign, (int)(center - start));
    }

    private void Render(int bytes, int center)
    {
        WavSamples.ToFloat(_encoded.AsSpan(0, bytes), _format.Encoding, _window);
        int channels = _format.Channels;
        int read = bytes / _format.BlockAlign;
        int needed = (int)Math.Min(2 * _hop, _frames - _generated);
        int last = Math.Max(0, read - needed);
        int start = _generated == 0 || _rate == 1 || needed < _hop ? center : Align(center, last);
        int count = (int)Math.Min(_hop, _frames - _generated);
        for (int frame = 0; frame < count; frame++)
        {
            double blend = _generated == 0 ? 1 : (double)frame / _hop;
            for (int channel = 0; channel < channels; channel++)
            {
                int index = frame * channels + channel;
                float sample = _window[start * channels + index];
                float mixed = (float)(_tail[index] + (sample - (double)_tail[index]) * blend);
                BinaryPrimitives.WriteSingleLittleEndian(_block.AsSpan(index * sizeof(float)), mixed);
                _tail[index] = _window[(Math.Min(read - 1, start + frame + _hop) * channels) + channel];
            }
        }
        _generated += count;
        _remaining = count * channels * sizeof(float);
        _next = 0;
    }

    // Search at roughly 8 kHz, then refine to an exact frame. Compare against a fixed number of positions per candidate.
    private int Align(int center, int last)
    {
        int step = Math.Max(1, _format.SampleRate / 8000);
        int best = center;
        double score = Similarity(center);
        for (int frame = 0; frame <= last; frame += step)
        {
            Consider(frame);
        }
        int from = Math.Max(0, best - step + 1);
        int end = Math.Min(last, best + step - 1);
        for (int frame = from; frame <= end; frame++)
        {
            Consider(frame);
        }
        return best;

        void Consider(int frame)
        {
            double value = Similarity(frame);
            if (value > score || (value == score && Math.Abs(frame - center) < Math.Abs(best - center)))
            {
                score = value;
                best = frame;
            }
        }
    }

    private double Similarity(int frame)
    {
        double product = 0;
        double energy = 0;
        int channels = _format.Channels;
        int stride = Math.Max(1, _hop / 96) * channels;
        for (int index = 0; index < _tail.Length; index += stride)
        {
            for (int channel = 0; channel < channels; channel++)
            {
                double a = _tail[index + channel];
                double b = _window[frame * channels + index + channel];
                product += a * b;
                energy += a * a + b * b;
            }
        }
        return energy > 0 ? 2 * product / energy : 0;
    }
}
