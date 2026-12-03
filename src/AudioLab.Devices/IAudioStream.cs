namespace AudioLab.Devices;

/// <summary>An open device stream. Its callback runs only between <see cref="Start"/> and <see cref="Stop"/>.</summary>
public interface IAudioStream : IDisposable
{
    /// <summary>Starts the device, and with it the callbacks.</summary>
    public void Start();

    /// <summary>Stops the device. No callback runs after this returns.</summary>
    public void Stop();

    /// <summary>The buffers the device has called back with since the stream opened.</summary>
    public long Callbacks { get; }

    /// <summary>The buffers the device reports as late or lost since the stream opened.</summary>
    public long Dropouts { get; }
}
