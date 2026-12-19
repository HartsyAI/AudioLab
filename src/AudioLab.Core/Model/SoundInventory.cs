namespace AudioLab.Core.Model;

/// <summary>The desktop sound model, its maximum duration in seconds and setup guidance when unavailable.</summary>
public sealed record SoundInventory(string Model, string Name, int Rate, double MaxSeconds, string? Setup);
