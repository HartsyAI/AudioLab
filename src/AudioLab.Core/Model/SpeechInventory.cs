namespace AudioLab.Core.Model;

/// <summary>Speech synthesis choices and setup guidance. Local absolute paths are never returned.</summary>
public sealed record SpeechInventory(string Model, IReadOnlyList<SpeechVoice> Voices, string? Setup)
{
    /// <summary>Every installed speaker pack can supply a blend. Only the main voice needs pronunciation files.</summary>
    public IReadOnlyList<SpeechVoice> BlendVoices { get; init; } = [];

    /// <summary>Setup guidance for Chatterbox, or null when all four local files are present.</summary>
    public string? ReferenceSetup { get; init; }
}
