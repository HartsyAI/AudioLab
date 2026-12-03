namespace AudioLab.Devices;

/// <summary>A MIDI input device the platform offers.</summary>
/// <param name="Id">The id the platform gives the device, which <see cref="IMidiInput.Open"/> takes.</param>
/// <param name="Name">The name a person sees.</param>
public readonly record struct MidiInputInfo(string Id, string Name);
