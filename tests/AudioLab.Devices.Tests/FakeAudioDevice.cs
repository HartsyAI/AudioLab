using AudioLab.Audio;

namespace AudioLab.Devices.Tests;

/// <summary>A device with a list of devices and a stream the test drives by hand, so no hardware is needed.</summary>
/// <param name="devices">The devices the device offers.</param>
internal sealed class FakeAudioDevice(params AudioDeviceInfo[] devices) : IAudioDevice
{
    /// <summary>The most recently opened stream.</summary>
    public FakeAudioStream? LastStream { get; private set; }

    public IReadOnlyList<AudioDeviceInfo> Devices() => devices;

    public IAudioStream Open(AudioStreamOptions options, AudioProcessCallback callback)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        if (options.InputDeviceId is not null && !HasDevice(options.InputDeviceId))
        {
            throw new ArgumentException($"No device has the id {options.InputDeviceId}.", nameof(options));
        }

        if (options.OutputDeviceId is not null && !HasDevice(options.OutputDeviceId))
        {
            throw new ArgumentException($"No device has the id {options.OutputDeviceId}.", nameof(options));
        }

        LastStream = new FakeAudioStream(options, callback);
        return LastStream;
    }

    private bool HasDevice(string id)
    {
        foreach (AudioDeviceInfo device in devices)
        {
            if (device.Id == id)
            {
                return true;
            }
        }

        return false;
    }
}
