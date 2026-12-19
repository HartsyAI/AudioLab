using AudioLab.Core.Model;
using AudioLab.Web.Components;
using AudioLab.Web.Services;

namespace AudioLab.Web.Screens;

/// <summary>The commands of the ruler's context menu and what choosing one does: on a place in time, add a marker there; on a marker,
/// edit or delete it.</summary>
public static class RulerMenu
{
    /// <summary>Finds the next distinct time in the ordered marker row, allowing for rounding to an audio frame.</summary>
    public static double? Adjacent(IReadOnlyList<Marker> markers, double position, bool next)
    {
        ArgumentNullException.ThrowIfNull(markers);
        const double Tolerance = 0.0001;
        return next
            ? markers.FirstOrDefault(marker => marker.Time > position + Tolerance)?.Time
            : markers.LastOrDefault(marker => marker.Time < position - Tolerance)?.Time;
    }

    /// <summary>The commands for a right-click at <paramref name="marker"/>, or at a place in time when it is null.</summary>
    /// <param name="marker">The marker under the press, or null.</param>
    /// <param name="canEdit">Whether the project may be edited now; when not, the commands are shown disabled.</param>
    public static IReadOnlyList<MenuItem> Items(MarkerId? marker, bool canEdit)
    {
        // The keyboard path to an add is M, at the playhead, so the item shows that shortcut.
        return marker is null
            ? [new MenuItem(Shortcuts.AddMarker.Id, "Add marker here", Shortcuts.AddMarker.Display, Disabled: !canEdit)]
            :
            [
                new MenuItem(Shortcuts.MarkerRename.Id, "Edit marker…", Shortcuts.MarkerRename.Display, Disabled: !canEdit),
                new MenuItem(Shortcuts.MarkerDelete.Id, "Delete marker", Shortcuts.MarkerDelete.Display, Destructive: true, Disabled: !canEdit),
            ];
    }

    /// <summary>Runs a chosen command: one marker command, or the edit dialog, which sends when it is confirmed.</summary>
    /// <param name="item">The chosen command.</param>
    /// <param name="seconds">Where the press landed, on the grid, for an add.</param>
    /// <param name="marker">The marker the press landed on, for a rename or a delete.</param>
    /// <param name="actions">What the screen can do to the markers.</param>
    /// <param name="rename">Opens the edit dialog for a marker.</param>
    public static Task ChooseAsync(MenuItem item, double seconds, MarkerId? marker, TimelineActions actions, Action<MarkerId> rename)
    {
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(rename);
        if (item.Disabled)
        {
            return Task.CompletedTask;
        }
        if (item.Id == Shortcuts.AddMarker.Id)
        {
            return actions.AddMarker(seconds);
        }
        if (marker is { } target && item.Id == Shortcuts.MarkerRename.Id)
        {
            rename(target);
        }
        else if (marker is { } removed && item.Id == Shortcuts.MarkerDelete.Id)
        {
            return actions.RemoveMarker(removed);
        }
        return Task.CompletedTask;
    }
}
