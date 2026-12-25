namespace AudioLab.Core.Model;

/// <summary>A separator and its outputs in engine order. A checkpoint on disk may still fail to load.</summary>
public sealed record StemModel(
    string Id,
    IReadOnlyList<string> Sources,
    bool CheckpointPresent,
    string? CheckpointHint = null,
    string? Licence = null,
    bool AutomaticDevice = false);
