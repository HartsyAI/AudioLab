using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using AudioLab.Core.Model;

namespace AudioLab.Core.Commands;

/// <summary>Fits a rendered tempo change to its whole file if the original selection still matches.</summary>
public sealed record ConformClip : Command
{
    /// <summary>The audio clip to conform.</summary>
    [Description("The audio clip to conform.")]
    public required ClipId Clip { get; init; }

    /// <summary>The file used to render the new audio.</summary>
    [Description("The original media file.")]
    public required MediaId Original { get; init; }

    /// <summary>The first second selected in the original file.</summary>
    [Description("The clip offset when rendering began, in seconds.")]
    [Range(0, ProjectLimits.MaxSeconds)]
    public required double Offset { get; init; }

    /// <summary>The length selected from the original file.</summary>
    [Description("The visible length when rendering began, in seconds.")]
    [Range(ProjectLimits.Tolerance, ProjectLimits.MaxSeconds)]
    public required double Length { get; init; }

    /// <summary>The tempo at the clip start used for this render.</summary>
    [Description("The target tempo in beats per minute.")]
    [Range(ProjectLimits.MinBpm, ProjectLimits.MaxBpm)]
    public required double TargetBpm { get; init; }

    /// <summary>The rendered media to play in full.</summary>
    [Description("The new media file.")]
    public required MediaId Media { get; init; }

    /// <summary>The duration of the rendered media in seconds.</summary>
    [Description("Length of the new file in seconds.")]
    [Range(ProjectLimits.Tolerance, ProjectLimits.MaxSeconds)]
    public required double Duration { get; init; }
}
