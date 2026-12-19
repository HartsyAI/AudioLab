using System.Globalization;
using System.Text;
using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Web.Interop;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace AudioLab.Web.Screens;

/// <summary>A whole-song map with a draggable viewport. Navigation is local to the viewer.</summary>
public sealed partial class SongOverview : IDisposable
{
    private const string MapId = "song-overview";
    private ProjectDocument? _drawn;
    private Dictionary<string, string> _paths = [];
    private OverviewWindow _window = new(0, 1);
    private IDisposable? _listener;
    private double? _grab;
    private double _playhead;

    /// <summary>Project whose clips, sections and markers are shown.</summary>
    [Parameter, EditorRequired]
    public ProjectDocument Document { get; set; } = default!;

    /// <summary>Arrangement duration in seconds including the ruler's trailing bars.</summary>
    [Parameter, EditorRequired]
    public double Length { get; set; }

    /// <summary>The scale of the main timeline.</summary>
    [Parameter, EditorRequired]
    public TimelineGeometry Geometry { get; set; }

    /// <summary>The timeline scroll container.</summary>
    [Parameter, EditorRequired]
    public string TimelineId { get; set; } = string.Empty;

    /// <summary>Visible lane area excluding the sticky headers.</summary>
    [Parameter, EditorRequired]
    public Func<(double Left, double Top, double Width)?> Viewport { get; set; } = default!;

    /// <summary>Whether another arrangement gesture already owns the pointer.</summary>
    [Parameter, EditorRequired]
    public Func<bool> CanScroll { get; set; } = default!;

    [Inject]
    private IElementView View { get; set; } = default!;

    [Inject]
    private PlaybackService Playback { get; set; } = default!;

    [Inject]
    private TrackColorMap Colors { get; set; } = default!;

    [Inject]
    private IPointerTracker Pointer { get; set; } = default!;

    [Inject]
    private IKeyGuard Guard { get; set; } = default!;

    /// <summary>Whether the user is steering the viewport by hand.</summary>
    internal bool Dragging => _grab is not null;

    private double Total => Geometry.Width(Length);

    private string WindowText => $"{TimeText.Counter(_window.Left * Length)} to {TimeText.Counter((_window.Left + _window.Width) * Length)}";

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        _playhead = CursorFraction;
        if (!ReferenceEquals(_drawn, Document))
        {
            _drawn = Document;
            Draw();
        }
    }

    /// <inheritdoc />
    protected override void OnAfterRender(bool firstRender)
    {
        if (firstRender)
        {
            if (OperatingSystem.IsBrowser())
            {
                _listener = new ViewportListener(TimelineId, Sync);
                Guard.PreventNavigationKeys(MapId, "slider");
            }
            Playback.Changed += UpdateCursor;
        }
        Sync();
    }

    private void Draw()
    {
        Dictionary<string, StringBuilder> paths = [];
        void Block(string color, double start, double end, double top, double height)
        {
            if (!paths.TryGetValue(color, out StringBuilder? path))
            {
                paths[color] = path = new StringBuilder();
            }
            double x = start / Length * 4096;
            double width = Math.Max(3, (end - start) / Length * 4096);
            path.Append(CultureInfo.InvariantCulture, $"M{x:0.##} {top:0.##}h{width:0.##}v{height:0.##}h{-width:0.##}Z");
        }
        double row = 84.0 / Math.Max(1, Document.Tracks.Count);
        for (int i = 0; i < Document.Tracks.Count; i++)
        {
            Track track = Document.Tracks[i];
            foreach (AudioClip clip in track.Clips)
            {
                Block(Colors.Token(clip.Color ?? track.Color), clip.Start, ClipRules.EndOf(clip), 14 + i * row, Math.Max(1, row * 0.85));
            }
            foreach (MidiClip clip in track.MidiClips)
            {
                Block(Colors.Token(clip.Color ?? track.Color), clip.Start, ClipRules.EndOf(clip), 14 + i * row, Math.Max(1, row * 0.85));
            }
        }
        foreach (Section section in Document.Sections)
        {
            Block(Colors.Token(section.Color), section.Start, section.End, 0, 10);
        }
        foreach (Marker marker in Document.Markers)
        {
            Block(Colors.Token(marker.Color), marker.Time, marker.Time, 0, 100);
        }
        _paths = paths.ToDictionary(pair => pair.Key, pair => pair.Value.ToString());
    }

    private void Sync()
    {
        if (Viewport() is { } view)
        {
            OverviewWindow window = OverviewWindow.From(view.Left, view.Width, Total);
            if (window != _window)
            {
                _window = window;
                StateHasChanged();
            }
        }
    }

    private double CursorFraction => Math.Clamp(Playback.Position / Length, 0, 1);

    private void UpdateCursor()
    {
        double fraction = CursorFraction;
        if (_playhead != fraction)
        {
            _playhead = fraction;
            StateHasChanged();
        }
    }

    private double? Position(double x) => View.Bounds(MapId) is { Width: > 0 } map ? Math.Clamp((x - map.Left) / map.Width, 0, 1) : null;

    private void Begin(PointerEventArgs press)
    {
        if (press.Button != 0 || _grab is not null || !CanScroll() || Position(press.ClientX) is not { } at)
        {
            return;
        }
        _grab = _window.Grab(at);
        Scroll(at, _grab.Value);
        Pointer.Begin(Move, End, Cancel);
    }

    private void Move(double x, double y)
    {
        if (_grab is { } grab && Position(x) is { } at)
        {
            Scroll(at, grab);
        }
    }

    private void Scroll(double at, double grab)
    {
        if (Viewport() is { } view)
        {
            View.ScrollTo(TimelineId, _window.Scroll(at, grab, Total), view.Top);
            Sync();
        }
    }

    private void End(double x, double y)
    {
        Move(x, y);
        Cancel();
    }

    private void Cancel() => _grab = null;

    private void Seek(MouseEventArgs press)
    {
        if (Position(press.ClientX) is { } at)
        {
            Playback.Seek(at * Length);
        }
    }

    private void Key(KeyboardEventArgs key)
    {
        if (key.AltKey || key.CtrlKey || key.MetaKey || key.ShiftKey)
        {
            return;
        }
        if (key.Key == "Enter")
        {
            Playback.Seek((_window.Left + _window.Width / 2) * Length);
            return;
        }
        double? target = key.Key switch
        {
            "ArrowLeft" or "ArrowDown" => _window.Left - _window.Width / 4,
            "ArrowRight" or "ArrowUp" => _window.Left + _window.Width / 4,
            "Home" => 0,
            "End" => 1,
            _ => null,
        };
        if (target is { } left)
        {
            Scroll(left, 0);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_grab is not null)
        {
            Pointer.Stop();
            Cancel();
        }
        Playback.Changed -= UpdateCursor;
        _listener?.Dispose();
    }
}
