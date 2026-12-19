using System.ComponentModel;
using AudioLab.Core.Model;

namespace AudioLab.Core.Commands;

/// <summary>Copies one track and its contents directly below the original. The two tracks share media files.</summary>
public sealed record DuplicateTrack : Command
{
    /// <summary>The original track.</summary>
    [Description("The track to duplicate.")]
    public required TrackId Track { get; init; }
}
