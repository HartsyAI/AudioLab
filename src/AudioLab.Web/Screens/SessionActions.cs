using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Web.Media;
using AudioLab.Web.Services;
using AudioLab.Web.Session;

namespace AudioLab.Web.Screens;

/// <summary>What the session screen can do to the project, handed down by the page that owns the connection, and why not when it cannot.</summary>
public sealed class SessionActions
{
    /// <summary>Blocks project edits but keeps independent HTTP work visible and cancellable during a reconnect.</summary>
    public static SessionActions ReadOnly(
        string reason, Func<Task>? reconnect = null, string? separationStatus = null, Func<Task>? cancelSeparation = null)
    {
        return new SessionActions
        {
            CanEdit = false,
            Reason = reason,
            Reconnect = reconnect,
            SeparationStatus = separationStatus,
            CancelSeparation = cancelSeparation,
        };
    }

    /// <summary>Whether the project may be edited from here now.</summary>
    public bool CanEdit { get; init; }

    /// <summary>Why it may not, for the tooltip of a control that would edit it; null when it may.</summary>
    public string? Reason { get; init; }

    /// <summary>Connects again and rejoins the project, or null when that cannot help (it is connected, or the project is gone).</summary>
    public Func<Task>? Reconnect { get; init; }

    /// <summary>Adds a track.</summary>
    public Func<Task> AddTrack { get; init; } = () => Task.CompletedTask;

    /// <summary>Adds an instrument track, which holds MIDI clips.</summary>
    public Func<Task> AddInstrumentTrack { get; init; } = () => Task.CompletedTask;

    /// <summary>Adds a bus without moving the selection away from the track that will send to it.</summary>
    public Func<Task> AddBus { get; init; } = () => Task.CompletedTask;

    /// <summary>The selected instrument's sound and sample.</summary>
    public InstrumentActions Instruments { get; init; } = new();

    /// <summary>Renders the instrument to an audio track in this project.</summary>
    public Func<TrackId, Task> Bounce { get; init; } = _ => Task.CompletedTask;

    /// <summary>What can be done to MIDI clips.</summary>
    public MidiActions Midi { get; init; } = new();

    /// <summary>The ABC notation and label of a clip.</summary>
    public ScoreActions Score { get; init; } = new();

    /// <summary>What can be done to a clip's lyrics.</summary>
    public LyricsActions Lyrics { get; init; } = new();

    /// <summary>What can be done to a track's effect chain.</summary>
    public EffectActions Effects { get; init; } = new();

    /// <summary>What can be done to a track's sends to the aux buses.</summary>
    public SendActions Sends { get; init; } = new();
    /// <summary>What can be done to the drum pattern.</summary>
    public BeatActions Beats { get; init; } = new();

    /// <summary>Renders the pattern with the chosen number of repeats and adds it on a new audio track.</summary>
    public Func<int, Task>? RenderBeat { get; init; }

    /// <summary>What can be done to a track's automation lane.</summary>
    public AutomationActions Automation { get; init; } = new();

    /// <summary>What can be done to a track group.</summary>
    public GroupActions Groups { get; init; } = new();

    /// <summary>What can be done to the sections of the arrangement.</summary>
    public SectionActions Sections { get; init; } = new();

    /// <summary>What can be done to the master: its fader and its limiter.</summary>
    public MasterActions Master { get; init; } = new();

    /// <summary>What can be done to the tempo, the time signature and the markers.</summary>
    public TimelineActions Timeline { get; init; } = new();

    /// <summary>Asks for the new name of a track.</summary>
    public Func<TrackId, Task> RenameTrack { get; init; } = _ => Task.CompletedTask;

    /// <summary>Edits one visual property of a track at a time.</summary>
    public AppearanceActions Appearance { get; init; } = new();

    /// <summary>Single-property edits for an audio or MIDI clip.</summary>
    public ClipEditorActions Clips { get; init; } = new();

    /// <summary>Moves a track directly to a target row in one edit.</summary>
    public Func<TrackId, MoveDirection, TrackId, Task<EditResult>> DropTrack { get; init; } =
        (_, _, _) => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Moves a track one step within the list or its group.</summary>
    public Func<TrackId, MoveDirection, Task<EditResult>> MoveTrack { get; init; } = (_, _) => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Removes a track after confirmation.</summary>
    public Func<TrackId, Task<EditResult>> RemoveTrack { get; init; } = _ => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Copies a track beside the original in the same group.</summary>
    public Func<TrackId, Task<EditResult>> DuplicateTrack { get; init; } = _ => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Toggles the mute of a track.</summary>
    public Func<TrackId, Task> ToggleMute { get; init; } = _ => Task.CompletedTask;

    /// <summary>Toggles the solo of a track.</summary>
    public Func<TrackId, Task> ToggleSolo { get; init; } = _ => Task.CompletedTask;

    /// <summary>Sets the fader of a track to a gain, from 0 up.</summary>
    public Func<TrackId, double, Task<EditResult>> SetVolume { get; init; } = (_, _) => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Sets the pan of a track, from -1 (left) to 1 (right).</summary>
    public Func<TrackId, double, Task<EditResult>> SetPan { get; init; } = (_, _) => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Reads the estimated tempo of the visible source interval.</summary>
    public Func<AudioClip, CancellationToken, Task<TempoEstimate>>? EstimateTempo { get; init; }

    /// <summary>Conforms the selected audio from its measured or entered tempo to the tempo at the clip start.</summary>
    public Func<AudioClip, double, double, CancellationToken, Task<EditResult>>? Conform { get; init; }

    /// <summary>Separates a clip into the chosen outputs, then places the new tracks.</summary>
    public Func<AudioClip, string, IReadOnlyList<string>, Task>? Separate { get; init; }

    /// <summary>Places generated audio on the captured track or adds a new track when none was selected.</summary>
    public Func<MediaSummary, TrackId?, double, Task>? PlaceGenerated { get; init; }

    /// <summary>Adds a drum lane with its sample in one command.</summary>
    public Func<MediaSummary, string, Task>? AddPad { get; init; }

    /// <summary>The current separation's progress, even if the user switched tabs.</summary>
    public string? SeparationStatus { get; init; }

    /// <summary>Stops waiting for the current separation before track placement begins.</summary>
    public Func<Task>? CancelSeparation { get; init; }

    /// <summary>Save the visible source interval in Media without editing the arrangement.</summary>
    public Func<AudioClip, Task<EditResult>>? SaveSample { get; init; }

    /// <summary>Copies a clip on its track.</summary>
    public Func<ClipId, Task<EditResult>> DuplicateClip { get; init; } = _ => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Splits an audio clip at a time on the timeline.</summary>
    public Func<ClipId, double, Task<EditResult>> SplitClip { get; init; } = (_, _) => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Deletes a clip.</summary>
    public Func<ClipId, Task<EditResult>> DeleteClip { get; init; } = _ => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Copies a portion of a take to the top of its track.</summary>
    public Func<TrackId, ClipId, ArrangementRange, Task<EditResult>> UseTake { get; init; } =
        (_, _, _) => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Copies the selection.</summary>
    public Func<ArrangementRange, Task<EditResult>> CopyRange { get; init; } = _ => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Copies and removes the selection.</summary>
    public Func<ArrangementRange, Task<EditResult>> CutRange { get; init; } = _ => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Pastes at the selection start.</summary>
    public Func<ArrangementRange, Task<EditResult>> PasteRange { get; init; } = _ => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Deletes the selected interval.</summary>
    public Func<ArrangementRange, Task<EditResult>> DeleteRange { get; init; } = _ => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Splits clips at the selected interval's edges.</summary>
    public Func<ArrangementRange, Task<EditResult>> SplitRange { get; init; } = _ => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Crossfades the facing edges of a pair of audio clips on each selected track.</summary>
    public Func<ArrangementRange, Task<EditResult>> CrossfadeRange { get; init; } = _ => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Moves a clip.</summary>
    public Func<ClipMove, Task> MoveClip { get; init; } = _ => Task.CompletedTask;

    /// <summary>Replaces audio on an existing clip without changing the source file.</summary>
    public Func<MediaReplacement, Task<EditResult>> ReplaceClip { get; init; } = _ => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Adds a media file as a clip at a place on an audio track.</summary>
    public Func<MediaPlacement, Task> AddClip { get; init; } = _ => Task.CompletedTask;

    /// <summary>Applies the changed arrangement settings in a single edit.</summary>
    public Func<EditMode?, string?, Task<EditResult>> SetPlacement { get; init; } =
        (_, _) => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Turns the metronome on or off.</summary>
    public Func<bool, Task> SetMetronome { get; init; } = _ => Task.CompletedTask;

    /// <summary>Goes back one undo step.</summary>
    public Func<Task> Undo { get; init; } = () => Task.CompletedTask;

    /// <summary>Goes forward one redo step.</summary>
    public Func<Task> Redo { get; init; } = () => Task.CompletedTask;
}
