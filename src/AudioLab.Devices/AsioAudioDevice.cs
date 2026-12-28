using System.Runtime.Versioning;
using AudioLab.Audio;
using NAudio.Wave;

namespace AudioLab.Devices;

/// <summary>One explicitly selected Windows ASIO driver. Querying its capabilities loads the driver.</summary>
[SupportedOSPlatform("windows")]
public sealed class AsioAudioDevice(string driverName) : IAudioDevice
{
    /// <summary>Lists registered driver names without opening any driver.</summary>
    public static IReadOnlyList<string> Drivers() => AsioDevice.GetDriverNames();

    /// <inheritdoc/>
    public IReadOnlyList<AudioDeviceInfo> Devices()
    {
        using AsioDevice driver = AsioDevice.Open(driverName);
        return [new AudioDeviceInfo(driverName, driverName, driver.Capabilities.NbInputChannels, driver.Capabilities.NbOutputChannels)];
    }

    /// <inheritdoc/>
    public IAudioStream Open(AudioStreamOptions options, AudioProcessCallback callback)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(callback);
        options.Validate();
        if (!options.Exclusive || (options.InputDeviceId != null && options.InputDeviceId != driverName)
            || (options.OutputDeviceId != null && options.OutputDeviceId != driverName))
        {
            throw new ArgumentException("Select the same ASIO driver in exclusive mode for both directions.", nameof(options));
        }

        return new Stream(driverName, options, callback);
    }

    private sealed class Stream : IAudioStream
    {
        private readonly AsioDevice _driver;
        private readonly AudioProcessCallback _callback;
        private readonly float[] _input;
        private readonly float[] _output;
        private long _frame;
        private long _callbacks;
        private long _dropouts;

        internal Stream(string name, AudioStreamOptions options, AudioProcessCallback callback)
        {
            _callback = callback;
            _input = new float[options.InputChannels * options.BufferFrames];
            _output = new float[options.OutputChannels * options.BufferFrames];
            _driver = AsioDevice.Open(name);
            try
            {
                int[] inputs = [.. Enumerable.Range(0, options.InputChannels)];
                if (options.OutputChannels == 0)
                {
                    _driver.AudioCaptured += Capture;
                    _driver.InitRecording(new AsioRecordingOptions
                    {
                        InputChannels = inputs,
                        SampleRate = options.SampleRate,
                        BufferSize = options.BufferFrames
                    });
                }
                else
                {
                    _driver.InitDuplex(new AsioDuplexOptions
                    {
                        InputChannels = inputs,
                        OutputChannels = [.. Enumerable.Range(0, options.OutputChannels)],
                        SampleRate = options.SampleRate,
                        BufferSize = options.BufferFrames,
                        Processor = Process
                    });
                }

                if (_driver.FramesPerBuffer != options.BufferFrames || _driver.CurrentSampleRate != options.SampleRate)
                {
                    throw new ArgumentException("The ASIO driver did not accept the selected buffer and rate.", nameof(options));
                }

                _driver.ResyncOccurred += (_, _) => Interlocked.Increment(ref _dropouts);
            }
            catch
            {
                _driver.Dispose();
                throw;
            }
        }

        public long Callbacks => Interlocked.Read(ref _callbacks);

        public long Dropouts => Interlocked.Read(ref _dropouts);

        public void Start() => _driver.Start();

        public void Stop() => _driver.Stop();

        private void Capture(object? sender, AsioAudioCapturedEventArgs args)
        {
            if (args.Frames * args.ChannelCount != _input.Length)
            {
                Interlocked.Increment(ref _dropouts);
                return;
            }

            for (int channel = 0; channel < args.ChannelCount; channel++)
            {
                Interleave(args.GetChannel(channel), channel, args.ChannelCount);
            }

            Invoke(args.Frames);
        }

        private void Process(in AsioProcessBuffers buffers)
        {
            if (buffers.Frames * buffers.InputChannelCount != _input.Length || buffers.Frames * buffers.OutputChannelCount != _output.Length)
            {
                for (int channel = 0; channel < buffers.OutputChannelCount; channel++)
                {
                    buffers.GetOutput(channel).Clear();
                }

                Interlocked.Increment(ref _dropouts);
                return;
            }

            for (int channel = 0; channel < buffers.InputChannelCount; channel++)
            {
                Interleave(buffers.GetInput(channel), channel, buffers.InputChannelCount);
            }

            _output.AsSpan().Clear();
            Invoke(buffers.Frames);
            for (int channel = 0; channel < buffers.OutputChannelCount; channel++)
            {
                Span<float> samples = buffers.GetOutput(channel);
                for (int frame = 0; frame < samples.Length; frame++)
                {
                    samples[frame] = _output[(frame * buffers.OutputChannelCount) + channel];
                }
            }
        }

        private void Interleave(ReadOnlySpan<float> samples, int channel, int channels)
        {
            for (int frame = 0; frame < samples.Length; frame++)
            {
                _input[(frame * channels) + channel] = samples[frame];
            }
        }

        private void Invoke(int frames)
        {
            try
            {
                _callback(_input, _output, frames, _frame);
            }
            catch
            {
                // Never unwind through the driver's unmanaged callback.
                _output.AsSpan().Clear();
                Interlocked.Increment(ref _dropouts);
            }

            _frame += frames;
            Interlocked.Increment(ref _callbacks);
        }

        public void Dispose() => _driver.Dispose();
    }
}
