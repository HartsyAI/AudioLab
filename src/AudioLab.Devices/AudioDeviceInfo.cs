namespace AudioLab.Devices;

/// <summary>An audio device the platform offers, with the channels it can carry in each direction.</summary>
/// <param name="Id">The id the platform gives the device, which an options record names.</param>
/// <param name="Name">The name a person sees.</param>
/// <param name="InputChannels">The most input channels the device can open with.</param>
/// <param name="OutputChannels">The most output channels the device can open with.</param>
public readonly record struct AudioDeviceInfo(string Id, string Name, int InputChannels, int OutputChannels);
