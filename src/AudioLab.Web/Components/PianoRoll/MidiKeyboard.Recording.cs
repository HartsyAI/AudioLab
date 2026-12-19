using AudioLab.Core.Api;
using AudioLab.Core.Model;
using AudioLab.Core.Playback;
using AudioLab.Web.Screens;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using AudioLab.Web.Session.Roll;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Components.PianoRoll;

/// <summary>One performance on the selected instrument, saved before the input is released.</summary>
public sealed partial class MidiKeyboard
{
    private MidiPerformance? _performance;
    private string _bars = "0";
    private bool _startedPlayback;
    private bool _saving;
    private bool _disposed;
    private (TransportState Transport, bool Loop, bool Ready) _lastPlayback;

    /// <summary>The project and tempo map for the take.</summary>
    [Parameter, EditorRequired]
    public ProjectDocument Document { get; set; } = null!;

    /// <summary>The open project's editing actions.</summary>
    [Parameter, EditorRequired]
    public SessionActions Actions { get; set; } = null!;

    [Inject]
    private IMidiTransfer Transfer { get; set; } = default!;

    [Inject]
    private SessionSelection Selection { get; set; } = default!;

    private string? RecordReason => _saving ? "Saving the previous take."
        : !Actions.CanEdit ? Actions.Reason ?? "Editing is unavailable."
        : !Playback.EngineRunning ? "Reconnect the MIDI input to start the audio engine."
        : Playback.Looping ? "Turn off looping to record a MIDI take."
        : _bars != "0" && Playback.Transport == TransportState.Playing ? "Stop playback or turn off count-in."
        : Transfer.Unavailable;

    private static IReadOnlyList<SegmentItem> Counts { get; } =
    [
        new("0", "Count-in off", Label: "Off"),
        new("1", "Count in one bar", Label: "1 bar"),
        new("2", "Count in two bars", Label: "2 bars"),
    ];

    private void SetBars(string bars) => _bars = bars;

    private void PlaybackChanged()
    {
        (TransportState, bool, bool) current = (Playback.Transport, Playback.Looping, Playback.EngineRunning);
        if (!_disposed && current != _lastPlayback)
        {
            _lastPlayback = current;
            _ = InvokeAsync(StateHasChanged);
        }
    }

    private async Task StartRecordingAsync()
    {
        if (_connected is null || _performance is not null || RecordReason is not null)
        {
            return;
        }
        _startedPlayback = Playback.Transport != TransportState.Playing;
        _performance = new MidiPerformance(Playback.MidiTime());
        Playback.EndingPass += EndPass;
        if (_bars != "0")
        {
            Playback.CountIn(_bars == "1" ? 1 : 2);
        }
        else if (_startedPlayback)
        {
            await Playback.PlayAsync();
            if (!Playback.EngineRunning)
            {
                await FinishAsync(false);
                Toasts.Show(ToastKind.Warning, Playback.Problem ?? "The audio engine is unavailable.");
            }
        }
    }

    private void EndPass()
    {
        Task save = FinishAsync(false);
        _ = InvokeAsync(async () =>
        {
            await save;
            if (!_disposed)
            {
                StateHasChanged();
            }
        });
    }

    private Task StopRecordingAsync() => FinishAsync(true);

    private async Task FinishAsync(bool stopPlayback)
    {
        if (_performance is not { } performance)
        {
            return;
        }
        _performance = null;
        Playback.EndingPass -= EndPass;
        MidiTake? take = performance.Finish(Document, Playback.MidiTime());
        if (stopPlayback && _startedPlayback)
        {
            Playback.Pause();
        }
        if (take is null)
        {
            Toasts.Show(ToastKind.Warning, performance.Overflow ? "MIDI take too large. Nothing saved." : "No notes recorded.");
            return;
        }
        _saving = true;
        try
        {
            MidiImportOutcome outcome = await Actions.Midi.Save(Transfer, Document.Id, Track, take);
            if (!outcome.Edit.Succeeded)
            {
                Toasts.Show(ToastKind.Error, outcome.Edit.Refusal ?? "The MIDI take could not be saved.");
                return;
            }
            if (!_disposed && outcome.Edit.Created.Count > 0 && Selection.Track == Track)
            {
                Selection.SelectClip(Track, ClipId.From(outcome.Edit.Created[0]));
            }
            Toasts.Show(outcome.Notice is null ? ToastKind.Success : ToastKind.Warning, outcome.Notice ?? "MIDI take saved.");
        }
        finally
        {
            _saving = false;
        }
    }
}
