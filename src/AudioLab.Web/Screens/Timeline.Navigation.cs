using AudioLab.Core.Playback;
using AudioLab.Web.Interop;
using AudioLab.Web.Media;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>Keeps scrolling in browser pixels and time in the shared arrangement scale.</summary>
public sealed partial class Timeline
{
    private double? _pendingLeft;
    private SongOverview? _map;

    /// <summary>Whether to draw the viewer's whole-song map above the ruler.</summary>
    [Parameter]
    public bool Overview { get; set; }

    [Inject]
    private IElementView View { get; set; } = default!;

    [Inject]
    private MediaDragState MediaDrag { get; set; } = default!;

    private bool Dragging => _moving is not null || _drag is not null || MediaDrag.Current is not null || Lanes.Drag is not null
        || (Overview && _map is { Dragging: true });

    /// <summary>Changes the shared scale before the parent redraws the lanes, ruler and lyrics together.</summary>
    public void ChangeZoom(int step)
    {
        if (Dragging || _length <= 0 || Viewport() is not { } area)
        {
            return;
        }
        _pendingLeft = Zoom.Change(step, area.Width, _length, area.Left, Playback.Position);
    }

    private void ApplyZoom()
    {
        if (_pendingLeft is { } left)
        {
            _pendingLeft = null;
            if (View.Scrolled(ElementId) is { } scroll)
            {
                View.ScrollTo(ElementId, left, scroll.Top);
            }
        }
    }

    private void FollowPlayback()
    {
        if (Zoom.Follow && Playback.Transport == TransportState.Playing && !Dragging && _pendingLeft is null
            && Viewport() is { } area && Zoom.Page(Playback.Position, area.Left, area.Width) is { } left)
        {
            View.ScrollTo(ElementId, left, area.Top);
        }
    }

    private (double Left, double Top, double Width)? Viewport()
    {
        if (View.Scrolled(ElementId) is { } scroll && View.Bounds(ElementId) is { } window
            && View.Bounds("timeline-corner") is { } corner)
        {
            // Allow for the vertical scrollbar and leave the last tick clear of the edge.
            double width = window.Width - corner.Width - 16;
            if (width > 0)
            {
                return (scroll.Left, scroll.Top, width);
            }
        }
        return null;
    }
}
