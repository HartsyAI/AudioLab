using AudioLab.Core.Model;
using AudioLab.Web.Components;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>The counter of the transport bar: the time and the bar and beat at the playhead, and the tempo and meter of the project, which
/// are edited in place.</summary>
public sealed partial class TransportCounter : IDisposable
{
    private const string BpmProblem = "Type the tempo as a number of beats a minute, such as 120 or 92.5.";

    private const string MeterProblem = "Type the time signature as two whole numbers with a slash, such as 3/4 or 6/8.";

    private IReadOnlyList<CounterCell> _cells = [];

    private CounterEdit? _tempo;

    private CounterEdit? _meter;

    private (double Bpm, TimeSignature Meter, SessionActions? Actions) _edited;

    /// <summary>The document, for the tempo, the meter and the bar grid.</summary>
    [Parameter, EditorRequired]
    public ProjectDocument Document { get; set; } = null!;

    /// <summary>What the screen can do to the project; when it cannot edit, the tempo and meter say why.</summary>
    [Parameter, EditorRequired]
    public SessionActions Actions { get; set; } = null!;

    [Inject]
    private PlaybackService Playback { get; set; } = default!;

    /// <inheritdoc />
    public void Dispose()
    {
        Playback.Changed -= OnChanged;
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        Playback.Changed += OnChanged;
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        // The edits are kept while what they hold is the same, so the cells compare equal and the position ticks draw nothing more.
        (double, TimeSignature, SessionActions?) now = (Document.Bpm, Document.TimeSignature, Actions);
        if (_tempo is null || _edited != now)
        {
            _edited = now;
            _tempo = TempoEdit(Document.Bpm);
            _meter = MeterEdit(Document.TimeSignature);
        }
        _cells = Cells();
    }

    // The position changes 25 times a second and the text far less often than that, so only a new text is drawn.
    private void OnChanged()
    {
        IReadOnlyList<CounterCell> now = Cells();
        if (!now.SequenceEqual(_cells))
        {
            _ = InvokeAsync(() =>
            {
                _cells = now;
                StateHasChanged();
            });
        }
    }

    private IReadOnlyList<CounterCell> Cells() =>
    [
        new("TIME", TimeText.Counter(Playback.Position), true),
        new("BARS", BarGrid.Position(Document, Playback.Position), true),
        new("TEMPO", TempoText.Bpm(Document.Bpm), Edit: _tempo),
        new("METER", TempoText.Meter(Document.TimeSignature), Edit: _meter),
    ];

    private CounterEdit TempoEdit(double bpm)
    {
        TimelineActions timeline = Actions.Timeline;
        return new CounterEdit
        {
            Name = "Tempo",
            Disabled = !Actions.CanEdit,
            Reason = Actions.Reason,
            Range = TempoText.BpmRange,
            Number = bpm,
            Format = TempoText.Bpm,
            Check = text => TempoText.TryParseBpm(text, out _) ? null : BpmProblem,
            // A value equal to the tempo changes nothing, so nothing is sent and undo is left alone.
            Commit = text => TempoText.TryParseBpm(text, out double typed) && typed != bpm ? timeline.SetTempo(typed) : Task.CompletedTask,
            Send = value => value != bpm ? timeline.SetTempo(value) : Task.CompletedTask,
        };
    }

    private CounterEdit MeterEdit(TimeSignature signature)
    {
        TimelineActions timeline = Actions.Timeline;
        return new CounterEdit
        {
            Name = "Time signature",
            Disabled = !Actions.CanEdit,
            Reason = Actions.Reason,
            Check = text => TempoText.TryParseMeter(text, out _, out _) ? null : MeterProblem,
            Commit = text => TempoText.TryParseMeter(text, out int numerator, out int denominator)
                && (numerator, denominator) != (signature.Numerator, signature.Denominator)
                    ? timeline.SetTimeSignature(numerator, denominator)
                    : Task.CompletedTask,
        };
    }
}
