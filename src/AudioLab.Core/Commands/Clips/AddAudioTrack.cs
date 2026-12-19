using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using AudioLab.Core.Model;

namespace AudioLab.Core.Commands;

/// <summary>Creates an audio track and places one stored media file on it in the same edit.</summary>
public sealed record AddAudioTrack : Command
{
    /// <summary>The audio file the clip plays.</summary>
    [Description("The media file to place on the new track.")]
    public required MediaId Media { get; init; }

    /// <summary>The length of the whole audio file in seconds.</summary>
    [Description("The duration of the media file in seconds.")]
    [Range(ProjectLimits.Tolerance, ProjectLimits.MaxSeconds)]
    public required double Duration { get; init; }

    /// <summary>The start time of the new clip, in seconds.</summary>
    [Description("Where the clip starts in the arrangement, in seconds.")]
    [Range(0.0, ProjectLimits.MaxSeconds)]
    public required double Start { get; init; }

    /// <summary>The name for both the track and the clip.</summary>
    [Description("A name for the track and clip, or leave it out to use automatic names.")]
    [MaxLength(ProjectLimits.MaxName)]
    public string? Name { get; init; }
}
