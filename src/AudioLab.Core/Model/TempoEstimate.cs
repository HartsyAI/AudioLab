namespace AudioLab.Core.Model;

/// <summary>An estimated tempo in beats per minute, absent when the audio has no clear pulse.</summary>
public sealed record TempoEstimate(double? Bpm);
