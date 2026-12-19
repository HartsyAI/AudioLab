using AudioLab.Core.Commands;

namespace AudioLab.Core.Api;

/// <summary>A recorded performance in seconds, with notes and control events relative to its start on the project timeline.</summary>
public sealed record MidiTake(
    double Start, double Length, IReadOnlyList<ImportedNote> Notes, IReadOnlyList<ImportedControlChange> ControlChanges);
