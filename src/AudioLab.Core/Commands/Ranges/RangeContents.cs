using AudioLab.Core.Model;

namespace AudioLab.Core.Commands;

/// <summary>Immutable clip selections held until the connection leaves the project or replaces its selection.</summary>
public sealed record RangeContents(ProjectId Project, double Start, double End, ValueList<RangeContents.Row> Rows)
{
    /// <summary>The portions of a single track, preserving empty rows and the order of overlapping clips.</summary>
    public sealed record Row(TrackKind Kind, ValueList<AudioClip> Audio, ValueList<MidiClip> Midi);
}
