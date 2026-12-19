namespace AudioLab.Engine;

/// <summary>One model load on a specific device. Required bytes include the model's working headroom.</summary>
public readonly record struct VramRequest(string Model, string Device, long RequiredBytes);
