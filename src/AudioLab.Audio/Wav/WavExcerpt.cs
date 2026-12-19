using AudioLab.Core.Model;
using AudioLab.Core.Rules;

namespace AudioLab.Audio.Wav;

/// <summary>Sequential WAV view of whole frames inside a source interval, without converting samples or copying metadata.</summary>
/// <remarks>The caller owns the source and must leave its position alone until the view is finished.</remarks>
public sealed class WavExcerpt : Stream
{
    // Allow for seconds converted to frames and back, without including a partial frame at either boundary.
    private const double FrameTolerance = 0.000001;

    private readonly Stream _source;
    private readonly byte[] _header;
    private readonly long _dataEnd;
    private long _position;

    /// <summary>Reads the source header and positions the source at the first complete frame.</summary>
    public WavExcerpt(Stream source, double offset, double length)
    {
        ArgumentNullException.ThrowIfNull(source);
        WavHeader selected = Interval(source, offset, length);
        _source = source;
        _source.Position = selected.DataOffset;
        _header = WavStreamWriter.BuildHeader(
            selected.SampleRate, selected.Channels, selected.BlockAlign / selected.Channels,
            selected.Frames, selected.Encoding == SampleEncoding.Float32);
        _dataEnd = _header.Length + selected.DataBytes;
    }

    /// <summary>Returns the byte range of just the complete frames inside a selection in seconds, retaining the source format.</summary>
    public static WavHeader Interval(Stream source, double offset, double length)
    {
        WavHeader format = WavReader.Read(source);
        double end = offset + length;
        if (!double.IsFinite(end) || offset < 0 || length <= 0 || end - format.Duration > MediaRules.DurationToleranceAtRate(format.SampleRate))
        {
            throw new WavFormatException("The selection is outside the source audio.");
        }
        long first = (long)Math.Ceiling(offset * format.SampleRate - FrameTolerance);
        long last = Math.Min(format.Frames, (long)Math.Floor(end * format.SampleRate + FrameTolerance));
        if (last <= first)
        {
            throw new WavFormatException("Select at least one complete audio frame.");
        }
        return format with { DataOffset = format.DataOffset + first * format.BlockAlign, DataBytes = (last - first) * format.BlockAlign };
    }

    /// <inheritdoc />
    public override long Length => _dataEnd + (_dataEnd & 1);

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
        if (ReadFraming(destination) is { } countRead)
        {
            return countRead;
        }
        int size = (int)Math.Min(count, _dataEnd - _position);
        _source.ReadExactly(destination[..size]);
        _position += size;
        return size;
    }

    /// <inheritdoc />
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ReadFraming(buffer.Span) is { } countRead)
        {
            return countRead;
        }
        int size = (int)Math.Min(buffer.Length, _dataEnd - _position);
        await _source.ReadExactlyAsync(buffer[..size], cancellationToken).ConfigureAwait(false);
        _position += size;
        return size;
    }

    private int? ReadFraming(Span<byte> buffer)
    {
        if (buffer.IsEmpty || _position == Length)
        {
            return 0;
        }
        if (_position < _header.Length)
        {
            int size = Math.Min(buffer.Length, _header.Length - (int)_position);
            _header.AsSpan((int)_position, size).CopyTo(buffer);
            _position += size;
            return size;
        }
        if (_position == _dataEnd)
        {
            // A mono 24-bit file with an odd frame count has one RIFF pad byte outside its data chunk.
            buffer[0] = 0;
            _position++;
            return 1;
        }
        return null;
    }
}
