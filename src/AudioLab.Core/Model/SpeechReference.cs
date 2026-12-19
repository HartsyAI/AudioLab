namespace AudioLab.Core.Model;

/// <summary>A bounded reference from the current user's media. Offset and length are seconds in the source file.</summary>
public sealed record SpeechReference(MediaId Media, double Offset, double Length)
{
    /// <summary>Chatterbox uses up to ten seconds for speaker conditioning.</summary>
    public const int MaxSeconds = 10;
}
