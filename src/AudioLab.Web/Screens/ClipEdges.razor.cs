using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Web.Components;
using AudioLab.Web.Interop;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace AudioLab.Web.Screens;

/// <summary>Draws an audio clip's linear fades. The selected clip has pointer handles for the Clip editor's numeric controls.</summary>
public sealed partial class ClipEdges : IDisposable
{
    private const double Grip = 12;
    private ClipEdgeDrag? _drag;
    private AudioClip? _original;
    private AudioClip? _preview;
    private TimelineGeometry _scale;
    private bool _busy;

    /// <summary>The current audio clip.</summary>
    [Parameter, EditorRequired]
    public AudioClip Audio { get; set; } = null!;

    /// <summary>The view that governs placement.</summary>
    [Parameter, EditorRequired]
    public ProjectDocument Document { get; set; } = null!;

    /// <summary>The scale of the arrangement.</summary>
    [Parameter, EditorRequired]
    public TimelineGeometry Geometry { get; set; }

    /// <summary>Available only on the selected, editable clip.</summary>
    [Parameter]
    public ClipEditorActions? Actions { get; set; }

    [Inject]
    private IPointerTracker Pointer { get; set; } = default!;

    [Inject]
    private IElementMetrics Metrics { get; set; } = default!;

    [Inject]
    private ToastService Toasts { get; set; } = default!;

    private AudioClip Shown => _preview ?? Audio;

    private double Width => Math.Max(2, Geometry.Width(ClipRules.VisibleLength(Shown)) - 2);

    private string Box => $"left: {Css.Px(Geometry.X(Shown.Start) + 1)}; width: {Css.Px(Width)}";

    private double Pixels(double duration) => duration / ClipRules.VisibleLength(Shown) * Width;

    private string InWidth => Css.Px(Pixels(Shown.FadeIn));

    private string OutWidth => Css.Px(Pixels(Shown.FadeOut));

    // Keep the two targets separate even when the slopes meet.
    private double LeftGrip => Math.Clamp(Pixels(Shown.FadeIn) - Grip / 2, 0, Math.Max(0, Width - 2 * Grip));

    private string InGrip => Css.Px(LeftGrip);

    private string OutGrip => Css.Px(Math.Clamp(Pixels(Shown.FadeOut) - Grip / 2, 0, Math.Max(0, Width - LeftGrip - 2 * Grip)));

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (_drag is not null && (Actions is null || Audio != _original || Geometry != _scale))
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

    private double? LaneX(double clientX) => Metrics.Origin("lane-surface") is { } origin ? clientX - origin.Left : null;

    /// <summary>Starts a preview on the selected clip. Pointer cancellation drops the preview without sending.</summary>
    internal void Begin(ClipEdge edge, bool fade, PointerEventArgs press)
    {
        if (_busy || _drag is not null || Actions is null || press.Button != 0 || LaneX(press.ClientX) is not { } x)
        {
            return;
        }
        _original = Audio;
        _scale = Geometry;
        _drag = new ClipEdgeDrag(Audio, edge, fade, x, Geometry, new GridSnap(Document));
        Pointer.Begin(Move, (end, y) => _ = ReleaseAsync(end), Cancel);
    }

    private void Move(double x, double y)
    {
        if (_drag is not null && LaneX(x) is { } at)
        {
            _preview = _drag.Preview(at);
            StateHasChanged();
        }
    }

    private void Cancel()
    {
        _drag = null;
        _preview = null;
        StateHasChanged();
    }

    private async Task ReleaseAsync(double x)
    {
        ClipEdgeDrag? drag = _drag;
        Cancel();
        if (Actions is not { } actions || LaneX(x) is not { } at || drag?.Commit(at) is not { } edit)
        {
            return;
        }
        _busy = true;
        try
        {
            EditResult result = edit.Fade
                ? await actions.Fade(Audio.Id, edit.Edge, edit.Value)
                : await actions.Trim(Audio.Id, edit.Edge, edit.Value);
            if (!result.Succeeded && result.Refusal is { } refusal)
            {
                Toasts.Show(ToastKind.Error, refusal);
            }
        }
        finally
        {
            _busy = false;
        }
    }
}
