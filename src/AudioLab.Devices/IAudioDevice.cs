using AudioLab.Audio;

namespace AudioLab.Devices;

/// <summary>Lists the audio devices of one platform and opens streams on them; no other project references a device library (D29).</summary>
public interface IAudioDevice
{
    /// <summary>The devices the platform offers, in the platform's order.</summary>
    public IReadOnlyList<AudioDeviceInfo> Devices();

    /// <summary>Opens a stream that calls <paramref name="callback"/> per buffer, silent until <see cref="IAudioStream.Start"/>.</summary>
    /// <exception cref="ArgumentException">The device refuses the options, such as an unknown device id.</exception>
    public IAudioStream Open(AudioStreamOptions options, AudioProcessCallback callback);
}
