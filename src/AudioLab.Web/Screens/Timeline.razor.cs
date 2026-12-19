using System.Globalization;
using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Web.Components;
using AudioLab.Web.Interop;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace AudioLab.Web.Screens;

/// <summary>The arrangement: one scroll container of rulers, track headers and lanes, with the corner and the headers sticky.</summary>
public sealed partial class Timeline : IDisposable
{
    private Task SetTrackPanAsync((TrackId Track, double Pan) change) => Actions.SetPan(change.Track, change.Pan);

    private const string ElementId = "timeline";

    private (int Row, double Start)? _moving;
    private (int Row, double Line)? _drop;

    /// <summary>Whether a pointer drag selects a range instead of moving a clip.</summary>
    [Parameter]
    public bool RangeTool { get; set; }

    /// <summary>The selection to draw over the lanes.</summary>
    [Parameter]
    public ArrangementRange? Interval { get; set; }

    /// <summary>Raised when a drag finishes.</summary>
    [Parameter]
    public EventCallback<ArrangementRange?> IntervalChanged { get; set; }

    private const string LaneSurfaceId = "lane-surface";

    private const string RulerId = "timeline-ruler";

    private Menu? _rulerMenu;

    private TempoChange? _tempoPoint;

    private IReadOnlyList<MenuItem> _rulerItems = [];

    private double _rulerSeconds;

    private MarkerId? _rulerMarker;

    private static readonly SegmentItem[] _markerChoices =
    [
        new("name", "Name", Label: "Name"),
        new("time", "Position", Label: "Position"),
        new("color", "Colour", Label: "Colour"),
    ];

    private MarkerId? _editingMarker;
    private string _markerProperty = "name";
    private string _markerTime = string.Empty;
    private int _markerColor;

    private string _markerName = string.Empty;

    private string? _markerError;

    private string? _markerFocus;

    private bool _markerBusy;

    private ProjectDocument? _laidOut;

    private TrackLayout _layout = null!;

    private TrackId? _appearance;

    private Track? AppearanceTrack => _appearance is { } id ? Document.Tracks.FirstOrDefault(track => track.Id == id) : null;

    private IReadOnlyList<BarLine> _bars = [];

    private double _length;

    private ClipId? _tabStop;

    private bool _guarded;

    private ClipDrag? _drag;

    /// <summary>The document.</summary>
    [Parameter, EditorRequired]
    public ProjectDocument Document { get; set; } = null!;

    /// <summary>What the screen can do to the project; when it cannot edit, the controls that would say why they do nothing.</summary>
    [Parameter, EditorRequired]
    public SessionActions Actions { get; set; } = null!;

    [Inject]
    private TimelineZoom Zoom { get; set; } = default!;

    [Inject]
    private SessionSelection Selection { get; set; } = default!;

    [Inject]
    private TrackColorMap Colors { get; set; } = default!;

    [Inject]
    private IElementFocus Focus { get; set; } = default!;

    [Inject]
    private IKeyGuard Guard { get; set; } = default!;

    [Inject]
    private IPointerTracker Pointer { get; set; } = default!;

    [Inject]
    private IElementMetrics Metrics { get; set; } = default!;

    [Inject]
    private ClipDragState Drags { get; set; } = default!;

    [Inject]
    private BottomPanelState Panel { get; set; } = default!;

    [Inject]
    private ToastService Toasts { get; set; } = default!;

    [Inject]
    private PlaybackService Playback { get; set; } = default!;

    private TimelineGeometry Geometry => Zoom.Geometry;

    private TrackLayout Layout => _layout;

    private IReadOnlyList<BarLine> Bars => _bars;

    private double Length => _length;

    private double LaneWidth => Math.Round(Geometry.Width(_length));

    private ClipId? TabStop => Selection.Clip ?? _tabStop;

    // The context menu is the library's, which runs only in a browser; elsewhere the ruler keeps its keys and draws no menu.
    private static bool InBrowser => OperatingSystem.IsBrowser();

    private IReadOnlyList<RulerRowKind> Kinds
    {
        get
        {
            List<RulerRowKind> kinds = [RulerRowKind.Sections];
            if (Document.TempoMap.Count > 0)
            {
                kinds.Add(RulerRowKind.Tempo);
            }
            if (Document.Markers.Count > 0)
            {
                kinds.Add(RulerRowKind.Markers);
            }
            kinds.Add(RulerRowKind.Bars);
            if (Document.View.Ruler == RulerMode.Time)
            {
                kinds.Add(RulerRowKind.Time);
            }
            return kinds;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Selection.Changed -= OnSelectionChanged;
        Lanes.AnnouncementChanged -= OnAnnouncement;
        Playback.Changed -= FollowPlayback;
        StopMove();
        if (_drag is { } drag)
        {
            // The screen went while a clip was lifted: the listeners are let go and the drag is dropped without a move.
            _drag = null;
            Pointer.Stop();
            Drags.End(drag);
        }
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        Selection.Changed += OnSelectionChanged;
        Lanes.AnnouncementChanged += OnAnnouncement;
        Playback.Changed += FollowPlayback;
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (!Actions.CanEdit || !ReferenceEquals(_laidOut, Document))
        {
            StopMove();
        }
        if (ReferenceEquals(_laidOut, Document))
        {
            return;
        }
        _laidOut = Document;
        _layout = TrackLayout.Of(Document);
        if (_drag is { Landing: false } drag && !drag.MatchesRows(Document, _layout))
        {
            Pointer.Stop();
            Finish(drag);
        }
        _length = SessionExtent.LengthSeconds(Document);
        Zoom.Limit(_length);
        _bars = BarGrid.Lines(Document, _length);
        Selection.Prune(Document);
        PruneAutomation();
        if (_tabStop is not { } stop || TrackOf(stop) is null)
        {
            _tabStop = ClipNavigator.First(Document);
        }
    }

    /// <inheritdoc />
    protected override void OnAfterRender(bool firstRender)
    {
        ApplyZoom();
        if (!_guarded && OperatingSystem.IsBrowser())
        {
            _guarded = true;
            Guard.PreventNavigationKeys(ElementId, "button");
            Guard.PreventNavigationKeys(ElementId, "application");
            Guard.PreventNavigationKeys(ElementId, "slider");
        }
    }

    private void OnSelectionChanged() => _ = InvokeAsync(StateHasChanged);

    private void OnAnnouncement() => _ = InvokeAsync(StateHasChanged);

    private Task AddTrack() => Actions.AddTrack();

    private Task AddInstrument() => Actions.AddInstrumentTrack();
    private void AddTempoPoint(double time)
    {
        double at = time < AudioLab.Core.Rules.TimelineRules.MinTempoChangeTime ? Bars[1].Time : time;
        _tempoPoint = new TempoChange(default, at, AudioLab.Core.Rules.TempoMap.From(Document).BpmAt(at));
    }

    private void EditTempoPoint(TempoChange point) => _tempoPoint = point;

    // The lanes start where the ruler does, so a press in the bars row is a time in the lanes' own pixels once their left edge is taken off.
    private void RulerSeek(MouseEventArgs press)
    {
        if (Metrics.Origin(LaneSurfaceId) is { } origin)
        {
            Playback.Seek(Geometry.Seconds(Math.Max(0, press.ClientX - origin.Left)));
        }
    }

    // Offer rename and delete on an existing marker, or add one at the press using the arrangement's placement mode.
    // The ruler starts where the lanes do, so its own left edge turns the press into seconds even with no track.
    private async Task RulerContextAsync(RulerPress press)
    {
        (double Left, double Top)? origin = Metrics.Origin(RulerId);
        if (press.Marker is null && origin is null)
        {
            return;
        }
        _rulerMarker = press.Marker;
        _rulerSeconds = origin is { } at ? new GridSnap(Document).Place(Geometry.Seconds(Math.Max(0, press.Press.ClientX - at.Left))) : 0;
        _rulerItems = RulerMenu.Items(press.Marker, Actions.CanEdit);
        StateHasChanged();
        // The menu shows the commands it was given at the last render, so it opens after the render that gives it these.
        await Task.Yield();
        if (_rulerMenu is { } menu)
        {
            await menu.OpenAtAsync(press.Press.ClientX, press.Press.ClientY);
        }
    }

    private Task RulerChosenAsync(MenuItem item) => RulerMenu.ChooseAsync(item, _rulerSeconds, _rulerMarker, Actions.Timeline, BeginMarkerEdit);

    // A focused marker's own keys: R renames it and Delete deletes it, once per press.
    private Task MarkerKeyAsync((MarkerId Marker, KeyboardEventArgs Key) press)
    {
        if (press.Key.Repeat || !Actions.CanEdit)
        {
            return Task.CompletedTask;
        }
        if (Shortcuts.MarkerRename.Matches(press.Key))
        {
            BeginMarkerEdit(press.Marker);
        }
        else if (Shortcuts.MarkerDelete.Matches(press.Key))
        {
            return Actions.Timeline.RemoveMarker(press.Marker);
        }
        return Task.CompletedTask;
    }

    private void StepMarker(bool next)
    {
        if (RulerMenu.Adjacent(Document.Markers, Playback.Position, next) is { } time)
        {
            JumpToMarker(time);
        }
    }

    private void JumpToMarker(double time)
    {
        Playback.Seek(time);
        if (Viewport() is { } area && Zoom.Reveal(time, area.Left, area.Width) is { } left)
        {
            View.ScrollTo(ElementId, left, area.Top);
        }
    }

    private void BeginMarkerEdit(MarkerId marker)
    {
        if (Document.Markers.FirstOrDefault(candidate => candidate.Id == marker) is not { } found)
        {
            return;
        }
        _editingMarker = marker;
        _markerProperty = "name";
        _markerTime = found.Time.ToString("R", CultureInfo.InvariantCulture);
        _markerColor = Colors.Nearest(found.Color) - 1;
        _markerName = found.Name;
        _markerError = null;
        _markerFocus = RulerRow.MarkerElementId(marker);
        StateHasChanged();
    }

    private void EndMarkerEdit(bool open)
    {
        if (!open)
        {
            _editingMarker = null;
            _markerError = null;
        }
    }

    private void ChooseMarkerProperty(string property)
    {
        _markerProperty = property;
        _markerError = null;
    }

    private string MarkerConfirm => _markerProperty switch
    {
        "time" => "Move marker",
        "color" => "Set colour",
        _ => "Rename marker",
    };

    private double? MarkerPosition => double.TryParse(_markerTime, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
        && seconds is >= 0 and <= ProjectLimits.MaxSeconds ? seconds : null;

    private string? MarkerBlock => !Actions.CanEdit ? Actions.Reason ?? "Editing is unavailable." : _markerProperty switch
    {
        "name" when string.IsNullOrWhiteSpace(_markerName) => "Enter a name for the marker.",
        "time" when MarkerPosition is null => "Enter a position in seconds within the project limits.",
        _ => null,
    };

    private async Task EditMarkerAsync()
    {
        if (_editingMarker is not { } marker || _markerBusy || MarkerBlock is not null)
        {
            return;
        }
        _markerBusy = true;
        EditResult result;
        try
        {
            result = await (_markerProperty switch
            {
                "time" => Actions.Timeline.MoveMarker(marker, MarkerPosition!.Value),
                "color" => Actions.Timeline.MarkerColor(marker, Colors.Values[_markerColor]),
                _ => Actions.Timeline.RenameMarker(marker, _markerName.Trim()),
            });
        }
        finally
        {
            _markerBusy = false;
        }
        if (_editingMarker != marker)
        {
            // The dialog was closed while the request was on its way: its answer has no dialog to show it in, so it is a toast.
            if (!result.Succeeded && result.Refusal is { } refusal)
            {
                Toasts.Show(ToastKind.Error, refusal);
            }
            return;
        }
        _markerError = result.Refusal;
        if (result.Succeeded)
        {
            _editingMarker = null;
        }
    }

    // The dialog has closed, so the focus goes back to the marker it was opened from.
    private Task RestoreMarkerFocus()
    {
        if (_markerFocus is { } id)
        {
            _markerFocus = null;
            Focus.Focus(id);
        }
        return Task.CompletedTask;
    }

    private void OpenAppearance(TrackId track)
    {
        SelectTrack(track);
        _appearance = track;
    }

    private void StartMove((TrackId Track, double Y) down)
    {
        if (!Actions.CanEdit || Dragging || Metrics.Origin(LaneSurfaceId) is not { } origin)
        {
            return;
        }
        int row = Layout.RowAt(down.Y - origin.Top);
        if (row < 0 || Document.Tracks[row].Id != down.Track)
        {
            return;
        }
        _moving = (row, down.Y - origin.Top);
        Pointer.Begin((x, y) => PreviewMove(y), (x, y) => _ = InvokeAsync(() => DropAsync(y)), ClearMove);
    }

    private void PreviewMove(double y)
    {
        (int Row, double Line)? next = null;
        if (_moving is { } source && Metrics.Origin(LaneSurfaceId) is { } origin)
        {
            double at = y - origin.Top;
            int over = Layout.RowAt(at);
            if (Math.Abs(at - source.Start) >= ClipDrag.Threshold)
            {
                if (_drop?.Row == over)
                {
                    return;
                }
                if (GroupRules.DropTrack(Document.Tracks, source.Row, over) is { } ordered)
                {
                    TrackId moving = Document.Tracks[source.Row].Id;
                    int row = ordered.TakeWhile(track => track.Id != moving).Count();
                    TrackLayout preview = TrackLayout.Of(Document with { Tracks = [.. ordered] });
                    next = (over, preview.Tops[row] + (over > source.Row ? preview.Heights[row] : 0));
                }
            }
        }
        if (_drop != next)
        {
            _drop = next;
            StateHasChanged();
        }
    }

    private void ClearMove()
    {
        _moving = null;
        _drop = null;
        StateHasChanged();
    }

    private void StopMove()
    {
        if (_moving is not null)
        {
            _moving = null;
            _drop = null;
            Pointer.Stop();
        }
    }

    private async Task DropAsync(double y)
    {
        PreviewMove(y);
        (int Row, double Start)? from = _moving;
        (int Row, double Line)? to = _drop;
        ClearMove();
        if (!Actions.CanEdit || from is not { } source || to is not { } target)
        {
            return;
        }
        TrackId track = Document.Tracks[source.Row].Id;
        TrackId destination = Document.Tracks[target.Row].Id;
        MoveDirection direction = target.Row > source.Row ? MoveDirection.Down : MoveDirection.Up;
        EditResult result = await Actions.DropTrack(track, direction, destination);
        if (result.Succeeded && Document.Tracks.Any(candidate => candidate.Id == track))
        {
            SelectTrack(track);
        }
    }

    private void SelectTrack(TrackId track) => Selection.SelectTrack(track);

    // A MIDI clip is opened in the piano roll: it becomes the selection and the panel shows its editor.
    private void OpenClip(ClipId clip)
    {
        SelectClip(clip);
        Panel.Show(BottomPanelState.PianoRoll);
    }

    // Double-clicking an empty part of an instrument lane makes a one-bar clip using the arrangement's placement mode.
    private async Task LaneDoubleClickAsync((TrackId Track, double X) click)
    {
        Track? track = Document.Tracks.FirstOrDefault(candidate => candidate.Id == click.Track);
        if (track is not { Kind: TrackKind.Instrument } || !Actions.CanEdit)
        {
            return;
        }
        double start = new GridSnap(Document).Place(Geometry.Seconds(click.X));
        EditResult result = await Actions.Midi.AddClip(track.Id, start);
        if (result.Succeeded && result.Created.Count > 0)
        {
            Selection.SelectClip(track.Id, ClipId.From(result.Created[0]));
        }
    }

    private void SelectClip(ClipId clip)
    {
        TrackId? track = TrackOf(clip);
        if (track is { } owner)
        {
            _tabStop = clip;
            Selection.SelectClip(owner, clip);
        }
    }

    private async Task ClipKeyAsync((ClipId Clip, KeyboardEventArgs Key) press)
    {
        if (IsNudge(press.Key))
        {
            if (Actions.CanEdit && ClipMoves.Nudge(Document, press.Clip, press.Key.Key) is { } nudge)
            {
                await Actions.MoveClip(nudge);
            }
            return;
        }
        if (press.Key.AltKey || press.Key.CtrlKey || press.Key.MetaKey)
        {
            // A chord that is not the arrangement's keeps its own meaning; Alt or Ctrl with an arrow is not a step to another clip.
            return;
        }
        ClipId? target = ClipNavigator.Next(Document, press.Clip, press.Key.Key);
        if (target is { } next)
        {
            SelectClip(next);
            await Task.Yield();
            Focus.Focus(Components.Clip.IdOf(next));
        }
    }

    // The nudge keys are the registry's: Alt with an arrow key, and no other modifier.
    private static bool IsNudge(KeyboardEventArgs key)
    {
        return Shortcuts.NudgeLeft.Matches(key) || Shortcuts.NudgeRight.Matches(key)
            || Shortcuts.NudgeUp.Matches(key) || Shortcuts.NudgeDown.Matches(key);
    }

    // A press on a clip selects it and, when the project can be edited, may become a drag; nothing is sent until the release.
    private Task ClipPointerDownAsync((ClipId Clip, PointerEventArgs Press) down)
    {
        SelectClip(down.Clip);
        (double Left, double Top)? origin = Metrics.Origin(LaneSurfaceId);
        if (!Actions.CanEdit || _moving is not null || origin is not { } at)
        {
            return Task.CompletedTask;
        }
        ClipDrag drag = new(Document, down.Clip, Geometry, Layout, down.Press.ClientX - at.Left, down.Press.ClientY - at.Top);
        _drag = drag;
        Drags.Begin(drag);
        // The lanes scroll under the pointer, so where the pointer is in them is read again on every move and on the release.
        Pointer.Begin(
            (x, y) =>
            {
                if (Metrics.Origin(LaneSurfaceId) is { } now)
                {
                    drag.Move(x - now.Left, y - now.Top);
                    Drags.Moved();
                }
            },
            (x, y) =>
            {
                if (Metrics.Origin(LaneSurfaceId) is { } now)
                {
                    drag.Move(x - now.Left, y - now.Top);
                }
                _ = InvokeAsync(() => ReleaseAsync(drag));
            },
            () => Finish(drag));
        return Task.CompletedTask;
    }

    private void Finish(ClipDrag drag)
    {
        if (ReferenceEquals(_drag, drag))
        {
            _drag = null;
        }
        Drags.End(drag);
    }

    private async Task ReleaseAsync(ClipDrag drag)
    {
        if (!ReferenceEquals(_drag, drag))
        {
            return;
        }
        ClipMove? move = drag.Commit();
        if (move is not { } send)
        {
            Finish(drag);
            return;
        }
        if (!Actions.CanEdit)
        {
            Toasts.Show(ToastKind.Warning, "The connection to the server was lost during the drag, so the clip was not moved.");
            Finish(drag);
            return;
        }
        // The clip stays where it lands, with its landing mark, until the move is answered and the new revision is drawn.
        drag.Settle();
        Drags.Moved();
        try
        {
            await Actions.MoveClip(send);
        }
        finally
        {
            Finish(drag);
        }
    }

    private TrackId? TrackOf(ClipId clip)
    {
        return Document.Tracks.FirstOrDefault(track => !TrackLayout.Hidden(Document, track)
            && (track.Clips.Any(c => c.Id == clip) || track.MidiClips.Any(c => c.Id == clip)))?.Id;
    }
}
