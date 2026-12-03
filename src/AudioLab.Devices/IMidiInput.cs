namespace AudioLab.Devices;

/// <summary>Lists the MIDI input devices and delivers their short messages, each with a timestamp.</summary>
public interface IMidiInput
{
    /// <summary>The MIDI input devices the platform offers, in the platform's order.</summary>
    public IReadOnlyList<MidiInputInfo> Inputs();

    /// <summary>Opens an input, and calls <paramref name="onMessage"/> on the device's thread for each message until the connection is disposed.</summary>
    /// <exception cref="ArgumentException">No input has that id.</exception>
    public IDisposable Open(string inputId, Action<MidiShortMessage> onMessage);
}
