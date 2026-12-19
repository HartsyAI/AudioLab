using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using AudioLab.Core.Model;

namespace AudioLab.Core.Commands;

/// <summary>Places the selected portion of a take above the other audio clips on its track.</summary>
public sealed record UseTake : Command
{
    /// <summary>The selected audio track, so a moved take will not edit another track.</summary>
    [Description("The track containing the take.")]
    public required TrackId Track { get; init; }

    /// <summary>The audio clip to take the excerpt from.</summary>
    [Description("The audio clip to take the excerpt from.")]
    public required ClipId Clip { get; init; }

    /// <summary>The start of the selection in seconds.</summary>
    [Description("The start of the selection in seconds.")]
    [Range(0, ProjectLimits.MaxSeconds)]
    public required double Start { get; init; }

    /// <summary>The end of the selection in seconds.</summary>
    [Description("The end of the selection in seconds, at least 0.001 after the start.")]
    [Range(0, ProjectLimits.MaxSeconds)]
    public required double End { get; init; }
}
