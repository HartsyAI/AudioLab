using System.Globalization;
using AudioLab.Core.Model;
using AudioLab.Web.Components;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>An explicit keyboard path to the same time and track range as a drag. Selecting alone cannot edit the project.</summary>
public sealed partial class RangeBar : IDisposable
{
    private (int Pairs, int Separate) _crossfades;

    [Inject]
    private ArrangementKeys Keys { get; set; } = default!;

    [Inject]
    private ToastService Toasts { get; set; } = default!;

    private bool _busy;
    private bool _editing;
    private bool _open;
    private string _start = string.Empty;
    private string _end = string.Empty;
    private string _first = string.Empty;
    private string _last = string.Empty;
    private string? _error;
    private TrackId[] _order = [];

    /// <summary>The project in which track numbers are interpreted.</summary>
    [Parameter, EditorRequired]
    public ProjectDocument Document { get; set; } = null!;

    /// <summary>Live commands and permissions.</summary>
    [Parameter, EditorRequired]
    public SessionActions Actions { get; set; } = null!;

    /// <summary>Preselects a single row in the keyboard dialog.</summary>
    [Parameter]
    public TrackId? Selected { get; set; }

    /// <summary>The last committed selection.</summary>
    [Parameter]
    public ArrangementRange? Interval { get; set; }

    /// <summary>Applies a selection or clears it after an edit.</summary>
    [Parameter]
    public EventCallback<ArrangementRange?> IntervalChanged { get; set; }

    /// <summary>Returns to the pointer tool.</summary>
    [Parameter]
    public EventCallback Done { get; set; }

    private string? SetupReason => _busy ? "Waiting for the project." : Document.Tracks.Count == 0 ? "Add a track first." : null;

    private string? Reason => SetupReason ?? (!Actions.CanEdit ? Actions.Reason ?? "Editing is unavailable."
        : Interval?.FirstRow(Document) is null ? "Select a range first." : null);

    private string DeleteText => Document.View.EditMode == EditMode.Shuffle ? "Delete and close gap" : "Delete range";

    private string? SplitReason => Reason ?? (Interval?.CanSplitAudio(Document) == true ? null : "Place a range edge inside an audio clip.");

    private string? CrossfadeReason => Reason ?? (_crossfades.Pairs > 0 ? null : "Select the facing ends of two unmuted audio clips.");

    /// <inheritdoc />
    protected override void OnInitialized() => Keys.RangeHandler = Handle;

    /// <inheritdoc />
    protected override void OnParametersSet() => _crossfades = Interval?.Crossfades(Document) ?? default;

    /// <inheritdoc />
    public void Dispose()
    {
        if (Keys.RangeHandler == Handle)
        {
            Keys.RangeHandler = null;
        }
    }

    private bool Handle(Interop.KeyChord chord)
    {
        Func<Task>? action = Shortcuts.RangeCopy.Matches(chord) ? CopyAsync
            : Shortcuts.RangeCut.Matches(chord) ? CutAsync
            : Shortcuts.RangePaste.Matches(chord) ? PasteAsync
            : Shortcuts.RangeCrossfade.Matches(chord) && CrossfadeReason is null ? CrossfadeAsync : null;
        if (_editing || Reason is not null || action is null)
        {
            return false;
        }
        if (!chord.Repeat)
        {
            _ = InvokeAsync(action);
        }
        return true;
    }

    private static string TrackSummary(int first, int count) => count == 1 ? $"Track {first + 1}" : $"Tracks {first + 1}–{first + count}";

    private static string ExactTimes(ArrangementRange range) =>
        string.Create(CultureInfo.InvariantCulture, $"{range.Start:0.######}–{range.End:0.######} s");

    private static CounterCell[] Times(ArrangementRange range) =>
    [
        new("START", TimeText.Counter(range.Start)),
        new("END", TimeText.Counter(range.End)),
        new("LENGTH", TimeText.Counter(range.End - range.Start)),
    ];

    private IReadOnlyList<TakeChoice> Takes => Interval is { } range ? TakeChoice.InRange(Document, range) : [];

    private Task ChooseTakeAsync(MenuItem item)
    {
        TakeChoice? choice = Takes.FirstOrDefault(candidate => candidate.Item == item);
        return choice is null || item.Disabled
            ? Task.CompletedTask
            : ApplyAsync(range => Actions.UseTake(choice.Track, choice.Clip, range));
    }

    private void Begin()
    {
        _order = [.. Document.Tracks.Select(track => track.Id)];
        int row = Interval?.FirstRow(Document) ?? Math.Max(0, Array.FindIndex(_order, id => id == Selected));
        _first = (row + 1).ToString(CultureInfo.InvariantCulture);
        _last = (row + (Interval?.Tracks.Count ?? 1)).ToString(CultureInfo.InvariantCulture);
        _start = (Interval?.Start ?? 0).ToString("R", CultureInfo.InvariantCulture);
        _end = Interval?.End.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty;
        _error = null;
        _editing = true;
        _open = true;
    }

    private void Closed() => _editing = false;

    private async Task ConfirmAsync()
    {
        if (!_order.SequenceEqual(Document.Tracks.Select(track => track.Id)))
        {
            _error = "Tracks changed. Cancel and select the range again.";
            return;
        }
        if (!int.TryParse(_first, NumberStyles.Integer, CultureInfo.InvariantCulture, out int first) ||
            !int.TryParse(_last, NumberStyles.Integer, CultureInfo.InvariantCulture, out int last) ||
            first < 1 || last < first || last > _order.Length)
        {
            _error = $"Choose tracks in order from 1 to {_order.Length}.";
            return;
        }
        if (Document.Tracks.Skip(first - 1).Take(last - first + 1).Any(track => TrackLayout.Hidden(Document, track)))
        {
            _error = "Expand folded groups before selecting a range across their tracks.";
            return;
        }
        if (!double.TryParse(_start, NumberStyles.Float, CultureInfo.InvariantCulture, out double start) ||
            !double.TryParse(_end, NumberStyles.Float, CultureInfo.InvariantCulture, out double end) || end < start ||
            ArrangementRange.Between(Document, first - 1, last - 1, start, end) is not { } selection)
        {
            _error = "Choose an interval within the project limits of at least 0.001 seconds.";
            return;
        }
        _open = false;
        await IntervalChanged.InvokeAsync(selection);
    }

    private Task SplitAsync() => SplitReason is null ? ApplyAsync(Actions.SplitRange) : Task.CompletedTask;

    private Task CrossfadeAsync() => CrossfadeReason is null
        ? ApplyAsync(Actions.CrossfadeRange, _crossfades.Separate > 0)
        : Task.CompletedTask;

    private Task CopyAsync() => ApplyAsync(Actions.CopyRange, copied: true);

    private Task CutAsync() => ApplyAsync(Actions.CutRange, copied: true);

    private Task PasteAsync() => ApplyAsync(Actions.PasteRange);

    private Task DeleteAsync() => ApplyAsync(Actions.DeleteRange);

    private async Task ApplyAsync(Func<ArrangementRange, Task<EditResult>> send, bool separate = false, bool copied = false)
    {
        if (Reason is not null || Interval is not { } range)
        {
            return;
        }
        _busy = true;
        try
        {
            EditResult result = await send(range);
            if (result.Succeeded && Interval == range)
            {
                if (copied)
                {
                    Toasts.Show(ToastKind.Info, "Range copied. Select matching tracks and paste at the start of the new range.");
                }
                if (separate)
                {
                    Toasts.Show(ToastKind.Info, "Applied separate fades where there was too little audio to overlap.");
                }
                await IntervalChanged.InvokeAsync(null);
            }
        }
        finally
        {
            _busy = false;
            // A page shortcut runs outside this component's button event and needs its own final render.
            StateHasChanged();
        }
    }
}
