using AudioLab.Core.Model;
using AudioLab.Web.Media;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>The sample assignment of a pad follows the lane id across reorders.</summary>
public sealed partial class DrumsPanel
{
    private BeatLaneId? _sampleId;
    private BeatLaneId? _sampleFocus;

    [Inject]
    private MediaLibrary Library { get; set; } = default!;

    private BeatLane? SampleLane => _sampleId is { } id ? Pattern.Lanes.FirstOrDefault(lane => lane.Id == id) : null;

    private static string SampleId(BeatLaneId id) => $"pad-sample-{id.Value}";

    private void LibraryChanged()
    {
        _dirty = true;
        _ = InvokeAsync(StateHasChanged);
    }

    private string SampleText(BeatLane lane) => lane.Media is { } id ? Library.Find(id.Value)?.Name ?? id.Value : "Choose sample";

    private void ChooseSample(BeatLane lane)
    {
        _sampleId = lane.Id;
        _sampleFocus = lane.Id;
        _dirty = true;
    }

    private void CloseSample()
    {
        _sampleId = null;
        _dirty = true;
    }

    private void RestoreSampleFocus()
    {
        if (_sampleFocus is { } id)
        {
            Focus.Focus(Pattern.Lanes.Any(lane => lane.Id == id) ? SampleId(id) : PanelId);
            _sampleFocus = null;
        }
    }
}
