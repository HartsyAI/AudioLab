namespace AudioLab.Core.Model;

/// <summary>The desktop sound model, its maximum duration in seconds and setup guidance when unavailable.</summary>
public sealed record SoundInventory(string Model, double MaxSeconds, string? Setup);
