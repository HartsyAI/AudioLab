using System.Globalization;
using AudioLab.Web.Interop;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace AudioLab.Web.Components;

/// <summary>The catalogue channel fader: a slot, a cap and the decibel scale at its left; with <see cref="OnCommit"/> it is a slider.</summary>
/// <remarks>It is dragged, stepped and reset as a knob is, and a disabled one stays in the tab order and says why.</remarks>
public sealed partial class Fader : IDisposable
{
    private SliderInput? _slider;

    /// <summary>The position along the scale, from 0 at the bottom to 1 at the top.</summary>
    [Parameter]
    public double Position { get; set; }

    /// <summary>The gain written as decibels, for a screen reader.</summary>
    [Parameter, EditorRequired]
    public string Text { get; set; } = string.Empty;

    /// <summary>What the fader sets, as a screen reader says it.</summary>
    [Parameter, EditorRequired]
    public string Label { get; set; } = string.Empty;

    /// <summary>Raised on release or after a key, with the new position from 0 to 1; with it the fader is a slider that can be changed.</summary>
    [Parameter]
    public EventCallback<double> OnCommit { get; set; }

    /// <summary>The position a double-click or the reset key puts the fader back to, from 0 to 1.</summary>
    [Parameter]
    public double DefaultPosition { get; set; }

    /// <summary>Writes the value at a position from 0 to 1 while it is dragged; without it the text stays as given.</summary>
    [Parameter]
    public Func<double, string>? Format { get; set; }

    /// <summary>The id of the slider element, so a test or a script can name the fader it is.</summary>
    [Parameter]
    public string? ElementId { get; set; }

    /// <summary>Whether the fader does nothing now; it stays focusable and its title says why.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Why the fader does nothing now, in one sentence.</summary>
    [Parameter]
    public string? Reason { get; set; }

    /// <summary>Whether a grab of this fader records now: the Space key grabs and the hint says so only then (D86).</summary>
    [Parameter]
    public bool GrabRecords { get; set; }

    [Inject]
    private IPointerTracker Pointer { get; set; } = default!;

    /// <summary>Called with the position when a press or the Space key grabs the fader; returns whether a recorder took the grab (D86).</summary>
    [Parameter]
    public Func<double, bool>? OnGrab { get; set; }

    /// <summary>Whether another control holds the grab of the pass this fader records now, so a press starts no drag (D86).</summary>
    [Parameter]
    public Func<bool>? GrabHeldElsewhere { get; set; }

    /// <summary>Raised with the position each time a grabbed fader moves, by the pointer or by an arrow key.</summary>
    [Parameter]
    public EventCallback<double> OnDrag { get; set; }

    /// <summary>Raised with the position and whether a send follows when a grab is let go (D86).</summary>
    [Parameter]
    public EventCallback<(double Place, bool Sends)> OnLetGo { get; set; }

    /// <summary>Raised when a pointer grab is taken down without a release, so the recording it fed can be dropped.</summary>
    [Parameter]
    public EventCallback OnCancel { get; set; }

    private SliderInput Slider => _slider ??= Attach(new SliderInput(
        () => Math.Clamp(Position, 0, 1),
        Pointer,
        () => StateHasChanged(),
        work => InvokeAsync(work),
        value => OnCommit.InvokeAsync(value)));

    private bool Interactive => OnCommit.HasDelegate;

    // A grab from the keyboard is held from Space going down until it goes up, and its place is kept for the release.
    private bool _held;

    private double _heldAt;

    private SliderInput Attach(SliderInput input)
    {
        // A press and a release run on the renderer. The release reaches the recorder before the send that follows it, so the send is the
        // release's own and the recorder is already let go when it arrives.
        input.Grabbed += place => OnGrab?.Invoke(place);
        input.Dragged += place => _ = InvokeAsync(() => OnDrag.InvokeAsync(place));
        input.LetGo += (place, sends) => _ = OnLetGo.InvokeAsync((place, sends));
        input.Cancelled += () => _ = InvokeAsync(() => OnCancel.InvokeAsync());
        return input;
    }

    // A held keyboard grab draws the place it holds: a touch or latch pass sends no track gain, so nothing else would hold the cap there.
    private double Travel => _held ? _heldAt : Slider.Travel;

    private string Percent => (Travel * 100).ToString("0.##", CultureInfo.InvariantCulture);

    private string Now => Math.Round(Travel * 100).ToString(CultureInfo.InvariantCulture);

    private string Shown => Format is { } format && (_held || Slider.Previewing) ? format(Travel) : Text;

    // The value in words for a screen reader: a readout without its unit gets the decibels.
    private string ValueText
    {
        get
        {
            string shown = Shown;
            return shown == "-inf" || shown.EndsWith(" dB", StringComparison.Ordinal) ? shown : $"{shown} dB";
        }
    }

    private string Hint
    {
        get
        {
            if (Disabled)
            {
                return Reason ?? "Not available.";
            }
            string reset = $"Double-click or {Shortcuts.ControlReset.Display} resets it.";
            return GrabRecords
                ? $"{Label}: {ValueText}. {reset} Hold {Shortcuts.FaderGrab.Display} to grab it for a pass."
                : $"{Label}: {ValueText}. {reset}";
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        // A grab that is still held when the fader goes is taken down, so the pass it fed is dropped rather than left open.
        if (_held || _slider?.Gesture is not null)
        {
            _held = false;
            _ = InvokeAsync(() => OnCancel.InvokeAsync());
        }
        _slider?.Dispose();
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        // The new position has been drawn, so the preview that stood in for it can go.
        Slider.Arrived(Math.Clamp(Position, 0, 1));
    }

    private Task PressAsync(PointerEventArgs press)
    {
        // A press cannot start a second grab while the keyboard or another control holds one: one grab at a time (the recorder refuses a second),
        // and a drag started anyway would take the holder's drag down.
        Slider.Press(press, Disabled || !Interactive || _held || GrabHeldElsewhere?.Invoke() == true);
        return Task.CompletedTask;
    }

    private async Task KeyAsync(KeyboardEventArgs key)
    {
        // The page leaves Space alone on a button, so the grab key does not start the transport.
        KeyChord chord = new(key.Key, key.CtrlKey || key.MetaKey, key.ShiftKey, key.AltKey, key.Repeat);
        if (Shortcuts.FaderGrab.Matches(chord))
        {
            // The fader holds only a grab the recorder took: with nothing playing, or another control holding, it stays free.
            double at = Travel;
            if (GrabRecords && !key.Repeat && !_held && Interactive && !Disabled && Slider.Gesture is null && OnGrab?.Invoke(at) == true)
            {
                _heldAt = at;
                _held = true;
            }
            return;
        }
        // While the keyboard holds a grab, only Up and Down step it (D86); every other key, reset included, does nothing until Space is up.
        if (_held)
        {
            if (key.Key is "ArrowUp" or "ArrowDown" && ValueGesture.Step(key.Key, key.ShiftKey, _heldAt) is { } stepped)
            {
                _heldAt = stepped;
                await OnDrag.InvokeAsync(stepped);
                // The step is also committed; the screen keeps a grab's send out of the track (D86).
                await Slider.Commit(stepped);
            }
            return;
        }
        // Home and End are the transport's keys (D61), so the fader takes neither.
        if (key.Key is "Home" or "End")
        {
            return;
        }
        await Slider.Key(key, Disabled, Math.Clamp(DefaultPosition, 0, 1));
    }

    private async Task KeyUpAsync(KeyboardEventArgs key)
    {
        if (key.Key == " " && _held)
        {
            await ReleaseHeldAsync();
        }
    }

    private async Task BlurAsync()
    {
        if (_held)
        {
            await ReleaseHeldAsync();
        }
    }

    private async Task ReleaseHeldAsync()
    {
        _held = false;
        // A keyboard grab's steps were sent while it was held, so its release sends nothing more.
        await OnLetGo.InvokeAsync((_heldAt, false));
    }

    private Task ResetAsync()
    {
        return Slider.Reset(Math.Clamp(DefaultPosition, 0, 1), Disabled);
    }
}
