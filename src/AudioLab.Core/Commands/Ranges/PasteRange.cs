using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using AudioLab.Core.Model;

namespace AudioLab.Core.Commands;

/// <summary>Pastes the range held by this connection at the requested time.</summary>
public sealed record PasteRange : Command
{
    /// <summary>Where the paste starts, in seconds.</summary>
    [Description("Where the paste starts, in seconds.")]
    [Range(0, ProjectLimits.MaxSeconds)]
    public required double Start { get; init; }

    /// <summary>The tracks the range applies to, from 1 to 1024.</summary>
    [Description("The tracks the range applies to, from 1 to 1024.")]
    [JsonConverter(typeof(ValueListJsonConverter<TrackId>))]
    [MinLength(1)]
    [MaxLength(ProjectLimits.MaxTracks)]
    public required ValueList<TrackId> Tracks { get; init; }

    /// <summary>The selection supplied by the project session, never by the caller.</summary>
    [JsonIgnore]
    public RangeContents? Contents { get; init; }
}
