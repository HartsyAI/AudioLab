using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using AudioLab.Core.Model;

namespace AudioLab.Core.Commands;

/// <summary>Places a set of separated stems at their source and mutes that clip in the same undo step.</summary>
public sealed record AddStemTracks : Command
{
    /// <summary>Maximum number of tracks in one separation edit.</summary>
    internal const int MaxOutputs = 12;

    /// <summary>The audio clip that supplied the mix.</summary>
    [Description("The source audio clip.")]
    public required ClipId Clip { get; init; }

    /// <summary>The original media used for separation.</summary>
    [Description("The source media when separation started.")]
    public required MediaId Original { get; init; }

    /// <summary>Start of the visible interval in source seconds.</summary>
    [Description("The clip offset when separation started, in seconds.")]
    [Range(0, ProjectLimits.MaxSeconds)]
    public required double Offset { get; init; }

    /// <summary>Length of the visible interval and of each output, in seconds.</summary>
    [Description("Length of the source selection and every output in seconds.")]
    [Range(ProjectLimits.Tolerance, ProjectLimits.MaxSeconds)]
    public required double Length { get; init; }

    /// <summary>One to twelve outputs in track order.</summary>
    [Description("One to twelve distinct stems. An instrumental may be paired only with vocals.")]
    [MinLength(1)]
    [MaxLength(MaxOutputs)]
    public required IReadOnlyList<StemOutput> Outputs { get; init; }
}
