using AudioLab.Core.Commands;
using AudioLab.Core.Model;
using AudioLab.Web.Services;

namespace AudioLab.Web.Screens;

/// <summary>Applies a single choice from the track appearance dialog as one server edit.</summary>
public sealed class AppearanceActions
{
    /// <summary>Sets the track colour.</summary>
    public Func<TrackId, string, Task<EditResult>> Color { get; init; } = (_, _) => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Sets the lane height in pixels.</summary>
    public Func<TrackId, double, Task<EditResult>> Height { get; init; } = (_, _) => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Sets a text or embedded image icon, or clears it.</summary>
    public Func<TrackId, string?, Task<EditResult>> Icon { get; init; } = (_, _) => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Connects the controls to the existing track commands.</summary>
    public static AppearanceActions For(LiveProject live)
    {
        ArgumentNullException.ThrowIfNull(live);
        return new AppearanceActions
        {
            Color = (track, color) => EditRunner.RunAsync(live, project =>
                live.SendAsync(new SetTrackColor { Project = project, Track = track, Color = color })),
            Height = (track, height) => EditRunner.RunAsync(live, project =>
                live.SendAsync(new SetTrackHeight { Project = project, Track = track, Height = height })),
            Icon = (track, icon) => EditRunner.RunAsync(live, project =>
                live.SendAsync(new SetTrackIcon { Project = project, Track = track, Icon = icon })),
        };
    }
}
