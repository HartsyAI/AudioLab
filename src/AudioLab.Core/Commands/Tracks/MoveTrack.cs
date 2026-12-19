using System.ComponentModel;
using AudioLab.Core.Model;
using AudioLab.Core.Rules;

namespace AudioLab.Core.Commands;

/// <summary>Moves a track one step or to a target row without separating groups.</summary>
public sealed record MoveTrack : Command
{
    /// <summary>The track to move.</summary>
    [Description("The track to move.")]
    public required TrackId Track { get; init; }

    /// <summary>Move up before this row or down after it. Omit for a single step.</summary>
    [Description("Move before this track when moving up or after it when moving down. Omit for a single step.")]
    public TrackId? Target { get; init; }

    /// <summary>Up or down the track list.</summary>
    [Description("Up or down the track list.")]
    public required MoveDirection Direction { get; init; }
}
