namespace AudioLab.Devices;

/// <summary>Lists the MIDI input devices and delivers their short messages, each with a timestamp.</summary>
public interface IMidiInput
{
    /// <summary>The MIDI input devices the platform offers, in the platform's order.</summary>
    public IReadOnlyList<MidiInputInfo> Inputs();

    /// <summary>Opens an input; calls <paramref name="onMessage"/> on the device's thread per message until disposed.</summary>
    /// <exception cref="ArgumentException">No input has that id.</exception>
    public IDisposable Open(string inputId, Action<MidiShortMessage> onMessage);
}
