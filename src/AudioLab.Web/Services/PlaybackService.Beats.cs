using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Web.Interop;

namespace AudioLab.Web.Services;

/// <summary>Drum previews use the current engine without starting or seeking the transport.</summary>
public sealed partial class PlaybackService
{
    private BeatPattern? _previewPattern;
    private int _previewTurn;

    /// <summary>Raised when a drum preview or the engine's readiness changes, independently of transport ticks.</summary>
    public event Action? PreviewChanged;

    /// <summary>Whether a drum loop is being prepared or playing.</summary>
    public bool PreviewLoop { get; private set; }

    /// <summary>The most recent preview failure. It survives the next worker status and clears on retry.</summary>
    public string? PreviewProblem { get; private set; }

    /// <summary>Auditions one pad or loops the current pattern. A newer request supersedes any pending one.</summary>
    public async Task AuditionBeatAsync(ProjectDocument document, BeatLane? pad = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (Phase == PlaybackPhase.Starting || !Available)
        {
            return;
        }
        StopBeat();
        PreviewProblem = null;
        int turn = ++_previewTurn;
        _previewPattern = document.BeatPattern;
        PreviewLoop = pad is null;
        PreviewChanged?.Invoke();
        double bpm = TempoMap.From(document).BpmAt(Position);
        try
        {
            if (!_host.Running && !await StartAsync())
            {
                if (turn == _previewTurn)
                {
                    ForgetPreview();
                }
                return;
            }
            if (turn != _previewTurn)
            {
                return;
            }
            BeatPattern pattern = pad is null ? document.BeatPattern : new BeatPattern
            {
                Steps = 1,
                Swing = 0,
                Lanes = [pad with { Gain = 1, Steps = [true] }],
            };
            ProjectDocument preview = document with
            {
                Tracks = [],
                Groups = [],
                Sections = [],
                Markers = [],
                TempoMap = [],
                Bpm = bpm,
                BeatPattern = pattern,
                Metronome = false,
            };
            await _host.AuditionBeatAsync(ProjectJson.Write(preview), pad is null);
        }
        catch (Exception exception) when (exception is AudioHostException or TimeoutException or OperationCanceledException or ProjectFormatException)
        {
            if (turn == _previewTurn)
            {
                PreviewProblem = "The drum preview could not play. Check the assigned samples in Media and try again.";
                StopBeat();
            }
        }
    }

    /// <summary>Stops the preview, including one that is starting the audio worker.</summary>
    public void StopBeat()
    {
        if (_previewPattern is not null)
        {
            ForgetPreview();
            _host.StopBeat();
        }
    }

    private void ForgetPreview()
    {
        _previewTurn++;
        _previewPattern = null;
        PreviewLoop = false;
        PreviewChanged?.Invoke();
    }
}
