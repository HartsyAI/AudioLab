using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AudioLab.Audio;
using Hexa.NET.MiniAudio;

namespace AudioLab.Devices;

/// <summary>One miniaudio stream with a managed callback rooted until native shutdown completes.</summary>
internal sealed unsafe class MiniAudioStream : IAudioStream
{
    private readonly MiniAudioDevice.Context _context;
    private readonly AudioProcessCallback _callback;
    private readonly int _inputs;
    private readonly int _outputs;
    private readonly MaDevice* _device;
    private GCHandle _root;
    private long _frame;
    private long _callbacks;
    private long _dropouts;
    private readonly Lock _control = new();
    private bool _disposed;

    /// <summary>Opens a stopped device using the exact endpoints chosen by the caller.</summary>
    internal MiniAudioStream(MiniAudioDevice.Context context, AudioStreamOptions options, AudioProcessCallback callback)
    {
        _context = context;
        _callback = callback;
        _inputs = options.InputChannels;
        _outputs = options.OutputChannels;
        MaDeviceId input = context.Resolve(options.InputDeviceId, true);
        MaDeviceId output = context.Resolve(options.OutputDeviceId, false);
        MaDeviceType type = _inputs == 0 ? MaDeviceType.Playback : _outputs == 0 ? MaDeviceType.Capture : MaDeviceType.Duplex;
        MaDeviceConfig config = MiniAudio.DeviceConfigInit(type);
        config.SampleRate = (uint)options.SampleRate;
        config.PeriodSizeInFrames = (uint)options.BufferFrames;
        config.Capture.PDeviceID = _inputs == 0 ? null : &input;
        config.Playback.PDeviceID = _outputs == 0 ? null : &output;
        config.Capture.Channels = (uint)_inputs;
        config.Playback.Channels = (uint)_outputs;
        config.Capture.Format = config.Playback.Format = MaFormat.F32;
        config.Capture.ShareMode = config.Playback.ShareMode = options.Exclusive ? MaShareMode.Exclusive : MaShareMode.Shared;
        config.DataCallback = (delegate* unmanaged[Cdecl]<MaDevice*, void*, void*, uint, void>)&Process;
        _device = (MaDevice*)NativeMemory.AllocZeroed((nuint)sizeof(MaDevice));
        try
        {
            _root = GCHandle.Alloc(this);
            config.PUserData = (void*)GCHandle.ToIntPtr(_root);
            MiniAudioDevice.Check(MiniAudio.DeviceInit(context.Handle, &config, _device));
        }
        catch
        {
            Release();
            throw;
        }
    }

    /// <inheritdoc/>
    public long Callbacks => Interlocked.Read(ref _callbacks);

    /// <inheritdoc/>
    public long Dropouts => Interlocked.Read(ref _dropouts);

    /// <inheritdoc/>
    public void Start()
    {
        lock (_control)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            MiniAudioDevice.Check(MiniAudio.DeviceStart(_device));
        }
    }

    /// <inheritdoc/>
    public void Stop()
    {
        lock (_control)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            MiniAudioDevice.Check(MiniAudio.DeviceStop(_device));
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Process(MaDevice* device, void* output, void* input, uint frames)
    {
        MiniAudioStream stream = (MiniAudioStream)GCHandle.FromIntPtr((nint)device->PUserData).Target!;
        Span<float> destination = new(output, output == null ? 0 : (int)frames * stream._outputs);
        ReadOnlySpan<float> source = new(input, input == null ? 0 : (int)frames * stream._inputs);
        try
        {
            stream._callback(source, destination, (int)frames, stream._frame);
        }
        catch
        {
            // An exception crossing the unmanaged callback would terminate the process.
            destination.Clear();
            Interlocked.Increment(ref stream._dropouts);
        }

        stream._frame += frames;
        Interlocked.Increment(ref stream._callbacks);
    }

    private void Release()
    {
        if (_root.IsAllocated)
        {
            _root.Free();
        }

        NativeMemory.Free(_device);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (_control)
        {
            if (!_disposed)
            {
                _disposed = true;
                MiniAudio.DeviceUninit(_device);
                Release();
                _context.Dispose();
            }
        }
    }
}
