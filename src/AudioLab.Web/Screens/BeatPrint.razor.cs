using System.Globalization;
using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Web.Components;
using AudioLab.Web.Services;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>Renders a whole number of pattern repeats to the arrangement.</summary>
public sealed partial class BeatPrint
{
    private static readonly IReadOnlyList<SegmentItem> _choices =
    [
        new("1", "One pass", Label: "×1"),
        new("2", "Two passes", Label: "×2"),
        new("4", "Four passes", Label: "×4"),
        new("8", "Eight passes", Label: "×8"),
    ];

    private string _repeats = "4";
    private bool _busy;

    [Inject]
    private PlaybackService Playback { get; set; } = default!;

    /// <summary>Current drum pattern.</summary>
    [Parameter, EditorRequired]
    public BeatPattern Pattern { get; set; } = null!;

    /// <summary>Available session actions.</summary>
    [Parameter, EditorRequired]
    public SessionActions Actions { get; set; } = null!;

    private string Caption => _busy ? "Rendering…" : "Render to track";

    private string? Block => _busy ? "Rendering the pattern."
        : !Actions.CanEdit || Actions.RenderBeat is null ? Actions.Reason ?? "Rendering is unavailable."
        : Pattern.Lanes.Any(BeatRules.Plays) ? null
        : "Choose a sample and enable a step on a lane with gain above zero.";

    private async Task PrintAsync()
    {
        if (Block is not null || Actions.RenderBeat is not { } render)
        {
            return;
        }
        _busy = true;
        Playback.StopBeat();
        try
        {
            await render(int.Parse(_repeats, CultureInfo.InvariantCulture));
        }
        finally
        {
            _busy = false;
        }
    }
}
