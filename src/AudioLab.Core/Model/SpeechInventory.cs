namespace AudioLab.Core.Model;

/// <summary>Speech synthesis choices and setup guidance. Local absolute paths are never returned.</summary>
public sealed record SpeechInventory(string Model, IReadOnlyList<SpeechVoice> Voices, string? Setup);
