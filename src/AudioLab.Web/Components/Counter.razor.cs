using System.Globalization;
using AudioLab.Web.Interop;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace AudioLab.Web.Components;

/// <summary>The catalogue counter: one well of cells split by a panel-coloured line. A cell with an edit swaps for typing on a click, and a
/// number cell also drags up and down and steps with the arrow keys; each change is one send.</summary>
public sealed partial class Counter : IDisposable
{
    private const string TypeHint = "Enter sets it, Escape cancels.";

    private string? _editing;

    private string _draft = string.Empty;

    private string? _problem;

    private string? _focus;

    private NumberScrub? _scrub;

    private string? _scrubbing;

    // A press that became a drag is followed by a click on the same cell; that click must not swap the cell for typing.
    private bool _dragged;

    private (string Name, double Value)? _held;

    private bool _sending;

    /// <summary>The cells, left to right.</summary>
    [Parameter, EditorRequired]
    public IReadOnlyList<CounterCell> Cells { get; set; } = [];

    /// <summary>What the counter is, as a screen reader says it.</summary>
    [Parameter]
    public string Label { get; set; } = "Position and tempo";

    [Inject]
    private IPointerTracker Pointer { get; set; } = default!;

    [Inject]
    private IElementFocus Focus { get; set; } = default!;

    /// <summary>The id of the button of an editable cell.</summary>
    public static string CellId(CounterEdit edit) => "counter-" + Slug(edit);

    /// <summary>The id of the text input an editable cell swaps to.</summary>
    public static string InputId(CounterEdit edit) => "counter-input-" + Slug(edit);

    /// <inheritdoc />
    protected override void OnAfterRender(bool firstRender)
    {
        if (_focus is { } id)
        {
            _focus = null;
            Focus.Focus(id);
        }
    }

    /// <summary>Swaps a cell for typing, as a click on it does; nothing happens while the cell is disabled.</summary>
    internal void BeginTyping(CounterEdit edit, CounterCell cell)
    {
        if (edit.Disabled)
        {
            return;
        }
        _editing = edit.Name;
        _draft = Shown(edit, cell);
        _problem = null;
        _focus = InputId(edit);
    }

    /// <summary>Takes the text typed so far, as the input does on every keystroke.</summary>
    internal void Typed(ChangeEventArgs change)
    {
        _draft = change.Value as string ?? string.Empty;
        _problem = null;
    }

    /// <summary>Answers a key in the typing input: Enter sends, Escape puts the cell back unchanged.</summary>
    internal Task TypingKeyAsync(KeyboardEventArgs key)
    {
        if (key.Key == "Enter")
        {
            return CommitTypingAsync(true);
        }
        if (key.Key == "Escape")
        {
            StopTyping(true);
        }
        return Task.CompletedTask;
    }

    /// <summary>Answers a key on a number cell: the arrow and page keys step it, and each step is one send.</summary>
    internal async Task KeyAsync(CounterEdit edit, KeyboardEventArgs key)
    {
        _dragged = false;
        if (edit.Disabled || edit.Range is not { } range || key.CtrlKey || key.MetaKey || key.AltKey)
        {
            return;
        }
        double now = ShownNumber(edit);
        if (NumberScrub.Step(range, key.Key, key.ShiftKey, now) is { } target && target != now)
        {
            await SendNumberAsync(edit.Name, target);
        }
    }

    /// <summary>Starts a drag on a number cell at a press, unless it is disabled, not the primary button, or a drag is on.</summary>
    internal void Press(CounterEdit edit, PointerEventArgs press)
    {
        _dragged = false;
        if (edit.Disabled || edit.Range is not { } range || press.Button != 0 || _scrub is not null)
        {
            return;
        }
        NumberScrub scrub = new(range, ShownNumber(edit), press.ClientY);
        _scrub = scrub;
        _scrubbing = edit.Name;
        string name = edit.Name;
        Pointer.Begin(
            (x, y) => Moved(scrub, y),
            (x, y) =>
            {
                Moved(scrub, y);
                _ = InvokeAsync(() => ReleaseAsync(name, scrub));
            },
            () => Cancel(scrub));
    }

    private Task ClickedAsync(CounterEdit edit, CounterCell cell)
    {
        if (_dragged)
        {
            _dragged = false;
            return Task.CompletedTask;
        }
        BeginTyping(edit, cell);
        return Task.CompletedTask;
    }

    // Leaving the input sends what was typed when it can be sent, and otherwise puts the cell back, so a stray click never leaves a bad value.
    private Task BlurredAsync(FocusEventArgs blur) => _editing is null ? Task.CompletedTask : CommitTypingAsync(false);

    private async Task CommitTypingAsync(bool returnFocus)
    {
        if (_editing is not { } name || Find(name) is not { } found)
        {
            StopTyping(false);
            return;
        }
        (CounterEdit edit, CounterCell cell) = found;
        string text = _draft.Trim();
        if (edit.Disabled || text == cell.Value)
        {
            StopTyping(returnFocus);
            return;
        }
        if (edit.Check(text) is { } problem)
        {
            if (returnFocus)
            {
                _problem = problem;
                return;
            }
            StopTyping(false);
            return;
        }
        StopTyping(returnFocus);
        await edit.Commit(text);
    }

    private void StopTyping(bool returnFocus)
    {
        if (_editing is { } name && returnFocus && Find(name) is { } found)
        {
            _focus = CellId(found.Edit);
        }
        _editing = null;
        _problem = null;
    }

    private void Moved(NumberScrub scrub, double y)
    {
        scrub.Move(y, Pointer.Shift);
        _dragged |= scrub.Active;
        _ = InvokeAsync(StateHasChanged);
    }

    private void Cancel(NumberScrub scrub)
    {
        if (ReferenceEquals(_scrub, scrub))
        {
            _scrub = null;
            _scrubbing = null;
            _ = InvokeAsync(StateHasChanged);
        }
    }

    private async Task ReleaseAsync(string name, NumberScrub scrub)
    {
        if (!ReferenceEquals(_scrub, scrub))
        {
            return;
        }
        _scrub = null;
        _scrubbing = null;
        if (scrub.Commit() is { } value)
        {
            await SendNumberAsync(name, value);
        }
        else
        {
            StateHasChanged();
        }
    }

    // One send at a time: a key pressed while a value is on its way is folded into the next send, so a held key sends one value per answer.
    private async Task SendNumberAsync(string name, double value)
    {
        _held = (name, value);
        StateHasChanged();
        if (_sending)
        {
            return;
        }
        _sending = true;
        try
        {
            double sent = double.NaN;
            while (_held is { } held && held.Value != sent && Find(held.Name) is { } found)
            {
                sent = held.Value;
                await found.Edit.Send(sent);
            }
        }
        finally
        {
            _sending = false;
            _held = null;
            StateHasChanged();
        }
    }

    private (CounterEdit Edit, CounterCell Cell)? Find(string name)
    {
        foreach (CounterCell cell in Cells)
        {
            if (cell.Edit is { } edit && edit.Name == name)
            {
                return (edit, cell);
            }
        }
        return null;
    }

    private bool IsEditing(CounterEdit edit) => _editing == edit.Name;

    private double ShownNumber(CounterEdit edit)
    {
        if (_scrub is { } scrub && _scrubbing == edit.Name)
        {
            return scrub.Value;
        }
        return _held is { } held && held.Name == edit.Name ? held.Value : edit.Number;
    }

    private string Shown(CounterEdit edit, CounterCell cell)
    {
        bool previewing = (_scrub is not null && _scrubbing == edit.Name) || (_held is { } held && held.Name == edit.Name);
        return previewing ? edit.Format(ShownNumber(edit)) : cell.Value;
    }

    private string AccessibleName(CounterEdit edit, CounterCell cell) => edit.Range is null ? $"{edit.Name} {Shown(edit, cell)}" : edit.Name;

    private string? ValueNow(CounterEdit edit) => edit.Range is null ? null : Number(ShownNumber(edit));

    private static string? ValueMin(CounterEdit edit) => edit.Range is { } range ? Number(range.Min) : null;

    private static string? ValueMax(CounterEdit edit) => edit.Range is { } range ? Number(range.Max) : null;

    private string Hint(CounterEdit edit, CounterCell cell)
    {
        if (edit.Disabled)
        {
            return edit.Reason ?? "Not available.";
        }
        string how = edit.Range is null ? "Click to type a new one." : "Drag up or down, use the arrow keys, or click to type.";
        return $"{edit.Name}: {Shown(edit, cell)}. {how}";
    }

    private static string Number(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Slug(CounterEdit edit) => edit.Name.ToLowerInvariant().Replace(' ', '-');

    /// <inheritdoc />
    public void Dispose()
    {
        // The counter went while a drag was on: the listeners are let go and nothing is sent.
        if (_scrub is not null)
        {
            _scrub = null;
            Pointer.Stop();
        }
    }
}
