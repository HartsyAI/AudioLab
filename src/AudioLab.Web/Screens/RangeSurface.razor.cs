using AudioLab.Core.Model;
using AudioLab.Web.Interop;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace AudioLab.Web.Screens;

/// <summary>Captures range drags above the lanes. Only release replaces the selection, so Escape keeps the prior range.</summary>
public sealed partial class RangeSurface : IDisposable
{
    private const string Surface = "range-surface";

    private ArrangementRange? _preview;
    private ProjectDocument? _drag;
    private TimelineGeometry _scale;
    private GridSnap? _grid;
    private int _row;
    private double _time;

    /// <summary>The project whose tracks can be selected.</summary>
    [Parameter, EditorRequired]
    public ProjectDocument Document { get; set; } = null!;

    /// <summary>Includes the additional height of open automation lanes.</summary>
    [Parameter, EditorRequired]
    public TrackLayout Layout { get; set; } = null!;

    /// <summary>The current horizontal scale.</summary>
    [Parameter, EditorRequired]
    public TimelineGeometry Geometry { get; set; }

    /// <summary>The committed interval, if any.</summary>
    [Parameter]
    public ArrangementRange? Interval { get; set; }

    /// <summary>Commits the new interval or clears a collapsed selection.</summary>
    [Parameter]
    public EventCallback<ArrangementRange?> IntervalChanged { get; set; }

    [Inject]
    private IPointerTracker Pointer { get; set; } = default!;

    [Inject]
    private IElementMetrics Metrics { get; set; } = default!;

    private string? Highlight
    {
        get
        {
            ArrangementRange? range = _drag is null ? Interval : _preview;
            if (range is null || range.FirstRow(Document) is not { } first)
            {
                return null;
            }
            int last = first + range.Tracks.Count - 1;
            double height = Layout.Tops[last] + Layout.Heights[last] - Layout.Tops[first];
            return $"left: {Css.Px(Geometry.X(range.Start))}; width: {Css.Px(Geometry.Width(range.End - range.Start))}; "
                + $"top: {Css.Px(Layout.Tops[first])}; height: {Css.Px(height)}";
        }
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (_drag is not null && (!ReferenceEquals(Document, _drag) || Geometry != _scale))
        {
            Stop();
        }
    }

    /// <inheritdoc />
    public void Dispose() => Stop();

    private void Stop()
    {
        if (_drag is not null)
        {
            Pointer.Stop();
            _drag = null;
            _preview = null;
        }
    }

    private void Begin(PointerEventArgs press)
    {
        if (press.Button != 0 || _drag is not null || Metrics.Origin(Surface) is not { } origin)
        {
            return;
        }
        _row = Layout.RowAt(press.ClientY - origin.Top);
        if (_row < 0)
        {
            return;
        }
        _grid = new GridSnap(Document);
        _scale = Geometry;
        _time = Seconds(press.ClientX - origin.Left);
        _drag = Document;
        Pointer.Begin(Move, End, Cancel);
    }

    private double Seconds(double x) => Math.Min(_grid!.Place(Geometry.Seconds(x)), ProjectLimits.MaxSeconds);

    private void Move(double x, double y)
    {
        if (Metrics.Origin(Surface) is { } origin)
        {
            _preview = ArrangementRange.Between(Document, _row, Layout.RowAt(y - origin.Top), _time, Seconds(x - origin.Left));
            StateHasChanged();
        }
        else
        {
            _preview = null;
        }
    }

    private void End(double x, double y)
    {
        Move(x, y);
        ArrangementRange? selection = _preview;
        Cancel();
        _ = IntervalChanged.InvokeAsync(selection);
    }

    private void Cancel()
    {
        _drag = null;
        _preview = null;
        StateHasChanged();
    }
}
