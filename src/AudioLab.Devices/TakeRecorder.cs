using AudioLab.Audio;

namespace AudioLab.Devices;

/// <summary>Records one take from a device's input into a buffer sized up front, so the device's callback never allocates.</summary>
/// <remarks>
/// A take starts once and stops once; a stopped recorder cannot start again. Optional backing playback never monitors the recording input.
/// Latency compensation drops the first frames of the take, and the default of 0 drops none; the round trip measured on the
/// owner's interface (D29) sets it. Disposing a recorder still running abandons the take: the device is stopped and the
/// samples are discarded. A buffer the device delivers short is counted as lost, not thrown on the audio thread.
/// </remarks>
public sealed class TakeRecorder : IDisposable
{
    private readonly float[] _samples;
    private readonly int _capacityFrames;
    private readonly int _channels;
    private readonly int _skipFrames;
    private readonly RecordingPlayback? _playback;
    private readonly AudioStreamOptions _options;
    private readonly IAudioStream _stream;
    private int _frames;
    private int _skipped;
    private long _overflowFrames;
    private long _lostBuffers;
    private long _startFrame = -1;
    private bool _recording;
    private bool _started;
    private bool _stopped;
    private bool _disposed;

    /// <summary>Opens the stream the take records from; nothing is recorded until <see cref="Start"/>.</summary>
    /// <param name="device">The device to open the stream on.</param>
    /// <param name="options">The stream's options; they need an input.</param>
    /// <param name="maxFrames">The most frames the take can hold; the rest of the input is dropped and counted.</param>
    /// <param name="latencyFrames">The frames to drop from the start of the take, for the device's round trip.</param>
    /// <param name="backing">Optional count-in and project playback on the same duplex clock as the input.</param>
    /// <exception cref="ArgumentException">The options have no input device.</exception>
    public TakeRecorder(IAudioDevice device, AudioStreamOptions options, int maxFrames, int latencyFrames = 0,
        RecordingCue? backing = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        if (options.InputDeviceId is null)
        {
            throw new ArgumentException("A take records an input, so the stream needs an input device.", nameof(options));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(maxFrames, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(latencyFrames);
        _options = options;
        _channels = options.InputChannels;
        _capacityFrames = maxFrames;
        _playback = backing is null ? null : new RecordingPlayback(options, backing);
        _skipFrames = checked(latencyFrames + (_playback?.LeadFrames ?? 0));
        _samples = new float[checked(maxFrames * _channels)];
        _stream = device.Open(options, OnBuffer);
    }

    /// <summary>Starts the device, and with it the recording. A take starts once.</summary>
    /// <exception cref="InvalidOperationException">The take has started or stopped before, or was disposed.</exception>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started)
        {
            throw new InvalidOperationException("The take has already started.");
        }

        if (_stopped)
        {
            throw new InvalidOperationException("A stopped take cannot start again; open a new recorder.");
        }

        _started = true;
        _recording = true;
        try
        {
            _stream.Start();
        }
        catch
        {
            _recording = false;
            _stopped = true;
            throw;
        }
    }

    /// <summary>Stops the device and returns what was recorded. Call it once, after <see cref="Start"/>.</summary>
    /// <remarks>
    /// If the device fails to stop, the exception is thrown and no take is returned; the recorder is then spent, and
    /// <see cref="Dispose"/> releases the stream.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The take was not started, or has already stopped.</exception>
    public RecordedTake Stop()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_started || _stopped)
        {
            throw new InvalidOperationException("Only a started take can stop, and only once.");
        }

        _recording = false;
        try
        {
            _stream.Stop();
        }
        finally
        {
            _stopped = true;
        }

        return new RecordedTake(
            new AudioFormat(_options.SampleRate, _channels),
            _samples.AsSpan(0, _frames * _channels).ToArray(),
            _frames == 0 ? null : _startFrame,
            _stream.Dropouts + _lostBuffers,
            _overflowFrames);
    }

    /// <summary>Releases the device stream. A take still running is abandoned: the device is stopped first and nothing is returned.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _recording = false;
        _stream.Dispose();
    }

    private void OnBuffer(ReadOnlySpan<float> input, Span<float> output, int frames, long firstFrame)
    {
        output.Clear();
        if (!_recording)
        {
            return;
        }

        _playback?.Render(output, frames);

        // A short buffer is kept as silence for its frames, so the frames after it stay at their place in the take.
        bool lost = input.Length < frames * _channels;
        if (lost)
        {
            _lostBuffers++;
        }

        int skip = Math.Min(_skipFrames - _skipped, frames);
        _skipped += skip;
        int keep = Math.Min(frames - skip, _capacityFrames - _frames);
        if (keep > 0)
        {
            if (_startFrame < 0)
            {
                _startFrame = firstFrame + skip;
            }

            Span<float> target = _samples.AsSpan(_frames * _channels, keep * _channels);
            if (lost)
            {
                target.Clear();
            }
            else
            {
                input.Slice(skip * _channels, keep * _channels).CopyTo(target);
            }

            _frames += keep;
        }

        _overflowFrames += frames - skip - keep;
    }
}
