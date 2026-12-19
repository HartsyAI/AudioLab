using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Web.Services;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>Listen to the pattern or one assigned sample without a project edit.</summary>
public sealed partial class DrumsPanel
{
    [Inject]
    private PlaybackService Playback { get; set; } = default!;

    private string LoopCaption => Playback.PreviewLoop ? "Stop audition" : "Audition loop";

    private string? Unavailable => !Playback.Available ? "Audio playback is unavailable."
        : Playback.Phase == PlaybackPhase.Starting ? "Starting the audio engine." : null;

    private string? LoopBlock => Playback.PreviewLoop ? null
        : Unavailable ?? (Pattern.Lanes.Any(BeatRules.Plays) ? null : "Choose a sample and turn on a step with gain above zero.");

    private string? PadBlock(BeatLane lane) => lane.Media is null ? "Choose a sample first." : Unavailable;

    private void PreviewChanged()
    {
        _dirty = true;
        _ = InvokeAsync(StateHasChanged);
    }

    private Task ToggleBeatAsync()
    {
        if (Playback.PreviewLoop)
        {
            Playback.StopBeat();
            return Task.CompletedTask;
        }
        return Playback.AuditionBeatAsync(Document);
    }
}
