using System.Runtime.InteropServices;
using AudioLab.Audio;
using Hexa.NET.MiniAudio;

namespace AudioLab.Devices;

/// <summary>WASAPI endpoints with separate capture and playback identities. Enumeration never starts a stream.</summary>
public sealed unsafe class MiniAudioDevice : IAudioDevice
{
    private readonly MaBackend _backend;

    /// <summary>Uses WASAPI with no automatic fallback to a different backend.</summary>
    public MiniAudioDevice() : this(MaBackend.Wasapi)
    {
    }

    /// <summary>Allows tests to use miniaudio's null backend without touching a physical endpoint.</summary>
    internal MiniAudioDevice(MaBackend backend)
    {
        _backend = backend;
    }

    /// <inheritdoc/>
    public IReadOnlyList<AudioDeviceInfo> Devices()
    {
        using Context context = new(_backend);
        return context.Endpoints.ConvertAll(endpoint => endpoint.Info);
    }

    /// <inheritdoc/>
    public IAudioStream Open(AudioStreamOptions options, AudioProcessCallback callback)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(callback);
        options.Validate();
        Context context = new(_backend);
        try
        {
            return new MiniAudioStream(context, options, callback);
        }
        catch
        {
            context.Dispose();
            throw;
        }
    }

    /// <summary>Checks a native control operation on the calling thread.</summary>
    internal static void Check(MaResult result)
    {
        if (result != MaResult.Success)
        {
            throw new InvalidOperationException($"miniaudio reported {result}.");
        }
    }

    /// <summary>Holds the native context until its stream has been uninitialized.</summary>
    internal sealed class Context : IDisposable
    {
        /// <summary>Opens only the backend whose native layout has been checked.</summary>
        internal Context(MaBackend backend)
        {
            if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
            {
                throw new PlatformNotSupportedException("This device adapter requires Windows x64.");
            }

            Handle = (MaContext*)NativeMemory.AllocZeroed(MiniAudio.ContextSizeof());
            MaResult result = MiniAudio.ContextInit(&backend, 1, default, Handle);
            if (result != MaResult.Success)
            {
                NativeMemory.Free(Handle);
                Check(result);
            }

            try
            {
                MaDeviceInfo* outputs;
                MaDeviceInfo* inputs;
                uint outputCount;
                uint inputCount;
                Check(MiniAudio.ContextGetDevices(Handle, &outputs, &outputCount, &inputs, &inputCount));
                Add(outputs, outputCount, MaDeviceType.Playback);
                Add(inputs, inputCount, MaDeviceType.Capture);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <summary>The native context owned by this instance.</summary>
        internal MaContext* Handle { get; }

        /// <summary>Endpoint descriptions and the native identifiers needed to open them.</summary>
        internal List<(AudioDeviceInfo Info, MaDeviceId Id)> Endpoints { get; } = [];

        /// <summary>Resolves the current endpoint by identity, never by its position or friendly name.</summary>
        internal MaDeviceId Resolve(string? id, bool input)
        {
            if (id is null)
            {
                return default;
            }

            foreach ((AudioDeviceInfo info, MaDeviceId native) in Endpoints)
            {
                if (info.Id == id && (input ? info.InputChannels : info.OutputChannels) > 0)
                {
                    return native;
                }
            }

            throw new ArgumentException("The selected endpoint is no longer available.", nameof(id));
        }

        private void Add(MaDeviceInfo* devices, uint count, MaDeviceType type)
        {
            for (int i = 0; i < count; i++)
            {
                MaDeviceId id = devices[i].Id;
                MaDeviceInfo detail = default;
                if (MiniAudio.ContextGetDeviceInfo(Handle, type, &id, &detail) != MaResult.Success)
                {
                    continue;
                }

                int channels = 0;
                foreach (MaDeviceInfo.NativeDataFormat format in detail.NativeDataFormats[..(int)detail.NativeDataFormatCount])
                {
                    channels = Math.Max(channels, (int)format.Channels);
                }

                if (Handle->Backend == MaBackend.Null)
                {
                    channels = 2;
                }

                string key = Handle->Backend == MaBackend.Null ? type.ToString() : new string(&id.Wasapi_0);
                string name = Marshal.PtrToStringUTF8((nint)(&devices[i].Name_0)) ?? key;
                bool capture = type == MaDeviceType.Capture;
                Endpoints.Add((new AudioDeviceInfo(key, name, capture ? channels : 0, capture ? 0 : channels), id));
            }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            MiniAudio.ContextUninit(Handle);
            NativeMemory.Free(Handle);
        }
    }
}
