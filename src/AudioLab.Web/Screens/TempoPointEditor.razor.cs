using System.Globalization;
using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Web.Components;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>Edits one point of the tempo map. The project start is edited in the transport.</summary>
public sealed partial class TempoPointEditor
{
    private static readonly SegmentItem[] _modes =
    [
        new("tempo", "Change BPM", Label: "Tempo"),
        new("move", "Move tempo change", Label: "Position"),
        new("remove", "Delete tempo change", Label: "Delete"),
    ];

    private string _position = string.Empty;
    private string _bpm = string.Empty;
    private string _mode = "tempo";
    private string? _error;
    private bool _open = true;
    private bool _busy;

    /// <summary>The selected point or an initial proposal with no allocated id.</summary>
    [Parameter, EditorRequired]
    public TempoChange Point { get; set; }

    /// <summary>The document used to check that the point still exists.</summary>
    [Parameter, EditorRequired]
    public ProjectDocument Document { get; set; } = null!;

    /// <summary>The current editing permissions and project commands.</summary>
    [Parameter, EditorRequired]
    public SessionActions Actions { get; set; } = null!;

    /// <summary>Removes this editor after the dialog closes.</summary>
    [Parameter]
    public EventCallback OnClose { get; set; }

    private bool Adding => Point.Id == default;

    private string Description => Adding
        ? "The transport sets the starting tempo. Enter a later position to change the beat grid without moving clips."
        : $"{TempoText.Bpm(Point.Bpm)} BPM at {TimeText.Counter(Point.Time)}. Deleting this change extends the previous tempo.";

    private string ConfirmText => Adding ? "Add tempo change" : _mode switch
    {
        "move" => "Move change",
        "remove" => "Delete change",
        _ => "Set tempo",
    };

    private double? Time => double.TryParse(_position, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
        && seconds is >= TimelineRules.MinTempoChangeTime and <= ProjectLimits.MaxSeconds ? seconds : null;

    private double? Bpm => TempoText.TryParseBpm(_bpm, out double bpm)
        && bpm is >= ProjectLimits.MinBpm and <= ProjectLimits.MaxBpm ? bpm : null;

    private string? Block => !Actions.CanEdit || _busy ? Actions.Reason ?? "Editing is unavailable."
        : !Adding && !Document.TempoMap.Contains(Point) ? "This point was edited or removed. Reopen the tempo row."
        : (Adding || _mode == "move") && Time is null ? "Enter a position of at least 0.01 seconds within the project limits."
        : _mode == "tempo" && Bpm is null ? "Enter a tempo from 1 to 1000 BPM."
        : null;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        _position = Point.Time.ToString("R", CultureInfo.InvariantCulture);
        _bpm = Point.Bpm.ToString("R", CultureInfo.InvariantCulture);
    }

    private void Choose(string mode)
    {
        _mode = mode;
        _error = null;
    }

    private void ChangeOpen(bool open) => _open = open;

    private async Task CommitAsync()
    {
        if (Block is not null)
        {
            return;
        }
        _busy = true;
        try
        {
            TimelineActions timeline = Actions.Timeline;
            EditResult result = await (_mode switch
            {
                "move" => timeline.MoveChange(Point.Id, Time!.Value),
                "remove" => timeline.DeleteChange(Point.Id),
                _ when Adding => timeline.AddChange(Time!.Value, Bpm!.Value),
                _ => timeline.ChangeBpm(Point.Id, Bpm!.Value),
            });
            _error = result.Refusal;
            if (result.Succeeded)
            {
                _open = false;
            }
        }
        finally
        {
            _busy = false;
        }
    }
}
