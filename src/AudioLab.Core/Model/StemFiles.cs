namespace AudioLab.Core.Model;

/// <summary>The saved WAV files by output name, belonging to the requesting user.</summary>
public sealed record StemFiles(IReadOnlyDictionary<string, MediaSummary> Files);
