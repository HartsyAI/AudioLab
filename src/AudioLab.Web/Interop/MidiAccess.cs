namespace AudioLab.Web.Interop;

/// <summary>Permission is requested only when the musician chooses to list inputs.</summary>
internal sealed record MidiAccess(Func<Task<IMidiPorts>>? Request)
{
    /// <summary>Web MIDI when the browser exposes it, otherwise an unavailable input.</summary>
    internal static MidiAccess Current => new(OperatingSystem.IsBrowser() && BrowserMidi.Supported ? ListAsync : null);

    private static async Task<IMidiPorts> ListAsync() =>
        OperatingSystem.IsBrowser() ? await BrowserMidi.RequestAsync() : throw new PlatformNotSupportedException();
}
