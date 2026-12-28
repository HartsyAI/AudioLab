using AudioLab.Core.Model;
using AudioLab.Web.Components;
using AudioLab.Web.Interop;
using AudioLab.Web.Media;
using AudioLab.Web.Screens;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using AudioLab.Web.Session.Effects;
using AudioLab.Web.Session.Roll;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Pages;

/// <summary>The route of one open project: it joins over the hub, draws every revision it is sent, and makes the edits the screen offers.</summary>
public sealed partial class SessionPage
{
    private LiveProject? _live;

    private SessionEditor? _editor;

    private MidiEditor? _midi;

    private EffectEditor? _effects;

    private SendEditor? _sends;
    private LyricsEditor? _lyrics;
    private BeatEditor? _beats;
    private InstrumentEditor? _instruments;
    private AutomationEditor? _automation;

    private GroupEditor? _groups;

    private SectionEditor? _sections;

    private MasterEditor? _master;

    private SessionActions _actions = SessionActions.ReadOnly("Opening the project.");

    private string? _opened;

    private string? _failure;

    private TrackId? _renaming;

    private bool _help;

    private string _name = string.Empty;

    private string? _renameError;

    private bool _busy;
    private bool _renderingTrack;

    private TrackId? _destination;

    [CascadingParameter]
    private IncomingAudio? Incoming { get; set; }

    private IEnumerable<Track> AudioTracks => _live?.Document?.Tracks.Where(track => track.Kind == TrackKind.Audio) ?? [];

    private string Destination => AudioTracks.FirstOrDefault(track => track.Id == _destination)?.Name ?? "New audio track";

    private MenuItem[] Destinations =>
    [
        new("", "New audio track", ""),
        .. AudioTracks.Select(track => new MenuItem(track.Id.Value, track.Name, "")),
    ];

    private void SelectDestination(MenuItem item) => _destination = item.Id.Length == 0 ? null : TrackId.From(item.Id);

    private void CancelImport(bool open)
    {
        if (!open)
        {
            Incoming?.Cancel();
        }
    }

    private async Task ImportAsync()
    {
        if (Incoming is not { Pending: true } audio || !_actions.CanEdit || _editor is not { } editor)
        {
            return;
        }
        TrackId? track = _destination;
        try
        {
            await audio.ImportAsync(async file =>
            {
                UploadJob job = Library.Add([file]).Single();
                await job.Ended;
                if (job.Result is not { } media)
                {
                    Library.Cancel(job.Id);
                    throw new InvalidOperationException(job.Failure ?? "The upload was cancelled.");
                }
                if (_editor != editor || !await PlaceAudioAsync(media, track, 0))
                {
                    throw new InvalidOperationException("The audio is in Media. It could not be added to the track.");
                }
            });
        }
        catch (Exception exception)
        {
            Toasts.Show(ToastKind.Error, exception.Message);
        }
    }

    private bool _adding;

    private bool _reconnecting;

    // Ends the requests that are still running when the page goes or moves to another project.
    private CancellationTokenSource? _separation;
    private string? _separationStatus;
    private bool _placingStems;

    private CancellationTokenSource _page = new();

    /// <summary>The project's id, from the address.</summary>
    [Parameter]
    public string Id { get; set; } = string.Empty;

    [Inject]
    private AutomationLanes Lanes { get; set; } = default!;

    [Inject]
    private LiveProjectFactory Factory { get; set; } = default!;

    [Inject]
    private SessionSelection Selection { get; set; } = default!;

    [Inject]
    private ToastService Toasts { get; set; } = default!;

    [Inject]
    private IShortcutListener Keys { get; set; } = default!;

    [Inject]
    private ClipDragState Drags { get; set; } = default!;
    [Inject]
    private BottomPanelState Panel { get; set; } = default!;

    [Inject]
    private RollDragState RollDrags { get; set; } = default!;

    [Inject]
    private LyricsDrags LyricsDrags { get; set; } = default!;

    [Inject]
    private DrumDrags DrumDrags { get; set; } = default!;

    [Inject]
    private PianoRollKeys RollKeys { get; set; } = default!;

    [Inject]
    private DrumKeys DrumKeys { get; set; } = default!;

    [Inject]
    private MediaApi ClipMedia { get; set; } = default!;

    [Inject]
    private MediaLibrary Library { get; set; } = default!;

    [Inject]
    private ArrangementKeys ArrangementKeys { get; set; } = default!;

    [Inject]
    private PlaybackService Playback { get; set; } = default!;

    [Inject]
    private AutomationRecorder Recorder { get; set; } = default!;

    [Inject]
    private IAutomationModeRules AutomationModes { get; set; } = default!;

    [Inject]
    private EffectsNavigator Effects { get; set; } = default!;

    [Inject]
    private ILogger<SessionPage> Log { get; set; } = default!;

    // Red means recording alone, so a connection that is lost or a project that cannot be followed is a caution, never an alarm.
    private StatusDot Dot => _live is { Ready: true } ? StatusDot.Go : StatusDot.Caution;

    private string StateText => _live?.Problem ?? _live switch
    {
        { Ready: true } => "Connected",
        { State: HubState.Connected } => "Joining the project: edits are paused",
        { State: HubState.Reconnecting } => "Reconnecting: edits are paused",
        { State: HubState.Disconnected } => "Disconnected: edits are paused",
        _ => "Connecting",
    };

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        // Leaving the page must not throw at the user: each step runs even when one before it failed, and the first failure is logged.
        Exception? failure = null;
        try
        {
            Keys.Stop();
        }
        catch (Exception exception)
        {
            failure ??= exception;
        }
        try
        {
            await CloseAsync();
        }
        catch (Exception exception)
        {
            failure ??= exception;
        }
        try
        {
            _page.Dispose();
        }
        catch (Exception exception)
        {
            failure ??= exception;
        }
        if (failure is not null)
        {
            SessionLog.CloseFailed(Log, failure);
        }
    }

    /// <inheritdoc />
    protected override async Task OnParametersSetAsync()
    {
        if (_opened != Id)
        {
            _opened = Id;
            await OpenAsync();
        }
    }

    /// <inheritdoc />
    protected override void OnAfterRender(bool firstRender)
    {
        if (firstRender && OperatingSystem.IsBrowser())
        {
            Keys.Listen(Press);
        }
    }

    private async Task OpenAsync()
    {
        await CloseAsync();
        _page = new CancellationTokenSource();
        _failure = null;
        Selection.Clear();
        Panel.Reset();
        LiveProject live = Factory.Create();
        _live = live;
        _editor = new SessionEditor(live);
        _midi = new MidiEditor(live);
        _effects = new EffectEditor(live, _midi.SendAsync);
        _sends = new SendEditor(live);
        _groups = new GroupEditor(live);
        _sections = new SectionEditor(live);
        _master = new MasterEditor(live);
        _lyrics = new LyricsEditor(live);
        _beats = new BeatEditor(live);
        _instruments = new InstrumentEditor(live);
        _automation = new AutomationEditor(live);
        live.Changed += OnLiveChanged;
        Playback.Follow(live);
        Recorder.Open(
            Playback,
            RecordingTarget,
            (track, parameter, pass, mode) => _actions.Automation.CommitPass(track, parameter, pass, mode));
        Recorder.Notice += OnRecorderNotice;
        Rebuild();
        try
        {
            await live.OpenAsync(Id, _page.Token);
        }
        catch (OperationCanceledException) when (_page.IsCancellationRequested)
        {
            // The page went, or moved to another project, while this one was opening: nothing is left to show it to.
            return;
        }
        catch (Exception exception)
        {
            // Whatever the failure was (a refusal, a server that is down, a socket that never opened), the page says so and offers to retry.
            if (ReferenceEquals(_live, live))
            {
                _failure = FailureText.Of(exception);
                await CloseAsync();
            }
        }
        Rebuild();
    }

    private async Task CloseAsync()
    {
        // A project switch or a close drops the pass in progress, without committing it.
        Recorder.Close();
        Recorder.Notice -= OnRecorderNotice;
        await _page.CancelAsync();
        if (_live is { } live)
        {
            live.Changed -= OnLiveChanged;
            Playback.Unfollow();
            _live = null;
            _editor = null;
            _midi = null;
            _effects = null;
            _sends = null;
            _groups = null;
            _sections = null;
            _master = null;
            _lyrics = null;
            _beats = null;
            _instruments = null;
            await live.DisposeAsync();
        }
    }

    // After the connection gave up there is no reconnecting by itself; this starts over on a new one and joins again.
    private async Task ReconnectAsync()
    {
        if (_live is not { } live || _reconnecting)
        {
            return;
        }
        _reconnecting = true;
        try
        {
            await live.ReconnectAsync(_page.Token);
        }
        catch (OperationCanceledException) when (_page.IsCancellationRequested)
        {
            // The page went while it was connecting.
        }
        catch (Exception exception)
        {
            Toasts.Show(ToastKind.Error, FailureText.Of(exception));
        }
        finally
        {
            _reconnecting = false;
            Rebuild();
            await InvokeAsync(StateHasChanged);
        }
    }

    private void OnLiveChanged()
    {
        // A connection that is lost or reconnecting drops a pass in progress: it is not committed on the next one, and the page says so.
        if (_live is not { Ready: true })
        {
            Recorder.Lost("The connection was lost, so the pass was not written.");
        }
        Rebuild();
        _ = InvokeAsync(StateHasChanged);
    }

    // The lane a pass records is the one RecordingLane names: none unless exactly one lane is in a recording mode the screen can choose.
    private AutomationTarget? RecordingTarget()
    {
        if (_live?.Document is not { } document || RecordingLane.Find(document, AutomationModes.UnavailableReason) is not { } lane)
        {
            return null;
        }
        return new AutomationTarget(lane.Track, lane.Parameter, lane.Mode, () => RestingOf(lane.Track, lane.Parameter));
    }

    private async Task<EditResult> ConformAsync(AudioClip clip, double from, double target, CancellationToken token)
    {
        if (_editor is not { } editor)
        {
            return EditResult.Refused("The project was closed.");
        }
        MediaSummary file = await ClipMedia.ConformAsync(clip, from, target, token);
        _ = Library.GeneratedAsync();
        token.ThrowIfCancellationRequested();
        if (_editor != editor)
        {
            return EditResult.Refused("The project changed. The render is available in Media.");
        }
        EditResult result = await editor.ConformAsync(clip, file, target);
        if (result.Succeeded && _editor == editor)
        {
            Toasts.Show(ToastKind.Success, $"Conformed “{clip.Name}” to {target:0.##} BPM.");
        }
        return result;
    }

    private async Task SeparateAsync(AudioClip clip, string model, IReadOnlyList<string> outputs)
    {
        if (_separation is not null || _editor is not { } editor)
        {
            return;
        }
        CancellationToken page = _page.Token;
        using CancellationTokenSource job = CancellationTokenSource.CreateLinkedTokenSource(page);
        _separation = job;
        try
        {
            await ShowSeparationAsync($"Separating “{clip.Name}” on CPU…");
            StemFiles files = await ClipMedia.SeparateAsync(clip, model, outputs, job.Token);
            _ = Library.GeneratedAsync();
            job.Token.ThrowIfCancellationRequested();
            if (_editor != editor)
            {
                return;
            }
            _placingStems = true;
            await ShowSeparationAsync("Adding separated tracks…");
            job.Token.ThrowIfCancellationRequested();
            EditResult result = await ShowAsync(editor.AddStemsAsync(clip, files));
            if (!page.IsCancellationRequested)
            {
                Toasts.Show(result.Succeeded ? ToastKind.Success : ToastKind.Info, result.Succeeded
                    ? $"Added {files.Files.Count} stem tracks and muted “{clip.Name}”."
                    : "The separated files are available in Media.");
            }
        }
        catch (OperationCanceledException) when (job.IsCancellationRequested)
        {
            if (!page.IsCancellationRequested)
            {
                Toasts.Show(ToastKind.Info, "Canceled placement. The current model call may take time to finish.");
            }
        }
        catch (Exception exception) when (exception is ApiException or IOException or HttpRequestException or TimeoutException)
        {
            if (!page.IsCancellationRequested)
            {
                Toasts.Show(ToastKind.Error, FailureText.Of(exception));
            }
        }
        finally
        {
            _separation = null;
            _placingStems = false;
            _separationStatus = null;
            if (!page.IsCancellationRequested)
            {
                await ShowSeparationAsync(null);
            }
        }
    }

    private Task CancelSeparationAsync() => _placingStems || _separation is null ? Task.CompletedTask : _separation.CancelAsync();

    private Task ShowSeparationAsync(string? status)
    {
        _separationStatus = status;
        Rebuild();
        return InvokeAsync(StateHasChanged);
    }

    private async Task<EditResult> SaveSampleAsync(AudioClip clip)
    {
        CancellationToken token = _page.Token;
        try
        {
            MediaSummary sample = await ClipMedia.SaveSampleAsync(clip, token);
            _ = Library.GeneratedAsync();
            if (!token.IsCancellationRequested)
            {
                Toasts.Show(ToastKind.Success, $"Saved “{sample.Name}” in Media.");
            }
            return EditResult.Applied(false, [sample.Id]);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return EditResult.Refused("The project was closed.");
        }
        catch (Exception exception) when (exception is ApiException or IOException or HttpRequestException or TimeoutException)
        {
            string reason = FailureText.Of(exception);
            if (!token.IsCancellationRequested)
            {
                Toasts.Show(ToastKind.Error, reason);
            }
            return EditResult.Refused(reason);
        }
    }

    private void OnRecorderNotice(string text) => Toasts.Show(ToastKind.Warning, text);

    // The control's value when no one holds it: the track's fader or its pan, as the document holds them now.
    private double RestingOf(TrackId track, AutomationParameter parameter)
    {
        Track? found = _live?.Document?.Tracks.FirstOrDefault(candidate => candidate.Id == track);
        return found is null ? 0 : parameter == AutomationParameter.Pan ? found.Pan : found.Volume;
    }

    // New actions whenever the state changes, so the screen sees that it may edit, or why it may not.
    private void Rebuild()
    {
        bool live = _live is { Ready: true };
        string reason = _live switch
        {
            { Problem: { } problem } => problem,
            { State: HubState.Reconnecting } => "Reconnecting to the server.",
            { State: HubState.Connected } => "Joining the project.",
            { State: HubState.Disconnected } => "Not connected to the server.",
            _ => "Connecting to the server.",
        };
        Func<Task>? cancel = _separation is null || _placingStems ? null : CancelSeparationAsync;
        _actions = !live
            ? SessionActions.ReadOnly(reason, _live is { CanReconnect: true } && !_reconnecting ? ReconnectAsync : null, _separationStatus, cancel)
            : new SessionActions
            {
                CanEdit = true,
                AddTrack = () => AddTrackAsync(TrackKind.Audio),
                AddInstrumentTrack = () => AddTrackAsync(TrackKind.Instrument),
                AddBus = () => AddTrackAsync(TrackKind.Bus),
                Midi = MidiActions.For(_midi!, ShowAsync),
                Effects = EffectActions.For(_effects!, ShowAsync),
                Sends = SendActions.For(_sends!, ShowAsync),
                Groups = GroupActions.For(_groups!, ShowAsync),
                Sections = SectionActions.For(_sections!, ShowAsync),
                Master = MasterActions.For(_master!, ShowAsync),
                Score = ScoreActions.For(_live!),
                Lyrics = LyricsActions.For(_lyrics!, ShowAsync),
                Beats = BeatActions.For(_beats!, ShowAsync),
                RenderBeat = RenderBeatAsync,
                Bounce = track => RenderTrackAsync(track, 1),
                Instruments = InstrumentActions.For(_instruments!, ShowAsync),
                Automation = AutomationActions.For(_automation!, ShowAsync, () => _live?.Document),
                Timeline = TimelineActions.For(_editor!, ShowAsync),
                Appearance = AppearanceActions.For(_live!),
                Clips = ClipEditorActions.For(_live!, _editor!, _midi!),
                RenameTrack = BeginRename,
                DropTrack = (track, direction, target) => ShowAsync(_editor!.MoveTrackAsync(track, direction, target)),
                MoveTrack = (track, direction) => ShowAsync(_editor!.MoveTrackAsync(track, direction)),
                DuplicateTrack = track => ShowAsync(_editor!.DuplicateTrackAsync(track)),
                RemoveTrack = _editor!.RemoveTrackAsync,
                ToggleMute = id => ToggleAsync(id, track => _editor!.SetMutedAsync(id, !track.Muted)),
                ToggleSolo = id => ToggleAsync(id, track => _editor!.SetSoloedAsync(id, !track.Soloed)),
                SetVolume = (track, gain) => ShowAsync(_editor!.SetVolumeAsync(track, gain)),
                SetPan = (track, pan) => ShowAsync(_editor!.SetPanAsync(track, pan)),
                ReplaceClip = change => ShowAsync(_editor!.ReplaceClipAsync(change)),
                AddClip = AddClipAsync,
                EstimateTempo = ClipMedia.EstimateTempoAsync,
                Conform = ConformAsync,
                SaveSample = SaveSampleAsync,
                Separate = SeparateAsync,
                PlaceGenerated = PlaceGeneratedAsync,
                AddPad = AddPadAsync,
                SeparationStatus = _separationStatus,
                CancelSeparation = cancel,
                MoveClip = move => ShowAsync(_editor!.MoveClipAsync(move.Clip, move.Start, move.Track)),
                DuplicateClip = clip => ShowAsync(_editor!.DuplicateClipAsync(clip)),
                SplitClip = (clip, at) => ShowAsync(_editor!.SplitClipAsync(clip, at)),
                DeleteClip = clip => ShowAsync(_editor!.DeleteClipAsync(clip)),
                UseTake = UseTakeAsync,
                CopyRange = range => ShowAsync(_editor!.CopyRangeAsync(range, false)),
                CutRange = range => ShowAsync(_editor!.CopyRangeAsync(range, true)),
                PasteRange = range => ShowAsync(_editor!.PasteRangeAsync(range)),
                DeleteRange = range => ShowAsync(_editor!.DeleteRangeAsync(range)),
                CrossfadeRange = range => ShowAsync(_editor!.CrossfadeRangeAsync(range)),
                SplitRange = range => ShowAsync(_editor!.SplitRangeAsync(range)),
                SetMetronome = on => ShowAsync(_editor!.SetMetronomeAsync(on)),
                SetPlacement = (mode, grid) => ShowAsync(_editor!.SetPlacementAsync(mode, grid)),
                Undo = () => HistoryAsync(_editor!.UndoAsync(), "undo"),
                Redo = () => HistoryAsync(_editor!.RedoAsync(), "redo"),
            };
    }

    private async Task AddPadAsync(MediaSummary file, string name)
    {
        if (Library.Find(file.Id) is null)
        {
            _ = Library.GeneratedAsync();
        }
        if (_beats is not { } beats)
        {
            return;
        }
        EditResult added = await ShowAsync(beats.AddPadAsync(name, MediaId.From(file.Id)));
        if (_beats == beats && added.Succeeded)
        {
            Toasts.Show(ToastKind.Success, $"Added “{file.Name}” to a new pad in Drums.");
        }
    }

    private async Task PlaceGeneratedAsync(MediaSummary file, TrackId? track, double start)
    {
        _ = Library.GeneratedAsync();
        if (!await PlaceAudioAsync(file, track, start))
        {
            Toasts.Show(ToastKind.Info, $"The generated audio is available in Media as “{file.Name}”.");
        }
    }

    private async Task<bool> PlaceAudioAsync(MediaSummary file, TrackId? track, double start)
    {
        if (_editor is not { } editor)
        {
            return false;
        }
        EditResult placed = await ShowAsync(track is { } id
            ? editor.AddClipAsync(new MediaPlacement(file, id, start))
            : editor.AddAudioTrackAsync(file, start));
        if (_editor != editor)
        {
            return false;
        }
        if (placed.Succeeded && placed.Created.Count == (track is null ? 2 : 1))
        {
            Selection.SelectClip(track ?? TrackId.From(placed.Created[0]), ClipId.From(placed.Created[^1]));
            return true;
        }
        return false;
    }

    private Task RenderBeatAsync(int repeats) => RenderTrackAsync(null, repeats);

    private async Task RenderTrackAsync(TrackId? instrument, int repeats)
    {
        if (_renderingTrack)
        {
            Toasts.Show(ToastKind.Info, "Wait for the current render to finish.");
            return;
        }
        if (_live?.Document is not { } project || _editor is not { } editor)
        {
            return;
        }
        _renderingTrack = true;
        CancellationToken token = _page.Token;
        double start = instrument is null ? new GridSnap(project).Place(Playback.Position) : 0;
        try
        {
            MediaSummary file = instrument is { } track
                ? await ClipMedia.BounceAsync(project.Id, track, token)
                : await ClipMedia.RenderBeatAsync(project.Id, start, repeats, token);
            _ = Library.GeneratedAsync();
            if (token.IsCancellationRequested || _editor != editor)
            {
                return;
            }
            EditResult placed = await ShowAsync(editor.AddAudioTrackAsync(file, start, instrument));
            if (!token.IsCancellationRequested && _editor == editor)
            {
                if (placed.Succeeded && placed.Created.Count == 2)
                {
                    Selection.SelectClip(TrackId.From(placed.Created[0]), ClipId.From(placed.Created[1]));
                    Toasts.Show(ToastKind.Success, instrument is null
                        ? "Rendered the pattern to a new track."
                        : "Bounced to a new track. The original instrument is still active.");
                }
                else
                {
                    Toasts.Show(ToastKind.Info, $"The render is available in Media as “{file.Name}”.");
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The page closed.
        }
        catch (Exception exception) when (exception is ApiException or IOException or HttpRequestException or TimeoutException)
        {
            if (!token.IsCancellationRequested)
            {
                Toasts.Show(ToastKind.Error, FailureText.Of(exception));
            }
        }
        finally
        {
            _renderingTrack = false;
        }
    }

    private async Task AddTrackAsync(TrackKind kind)
    {
        // A second press while the first is on its way would add a second track.
        if (_adding)
        {
            return;
        }
        _adding = true;
        try
        {
            EditResult result = await ShowAsync(_editor!.AddTrackAsync(kind));
            // Keep the source selected so Add send is immediately available in the mixer.
            if (kind != TrackKind.Bus && result.Succeeded && result.Created.Count > 0)
            {
                Selection.SelectTrack(TrackId.From(result.Created[0]));
            }
        }
        finally
        {
            _adding = false;
        }
    }

    private async Task AddMidiClipAsync(TrackId track)
    {
        EditResult result = await _actions.Midi.AddClip(track, null);
        if (result.Succeeded && result.Created.Count > 0)
        {
            Selection.SelectClip(track, ClipId.From(result.Created[0]));
        }
    }

    private async Task<EditResult> UseTakeAsync(TrackId track, ClipId clip, ArrangementRange range)
    {
        EditResult result = await ShowAsync(_editor!.UseTakeAsync(track, clip, range));
        if (result.Succeeded && result.Created.Count > 0)
        {
            Selection.SelectClip(track, ClipId.From(result.Created[0]));
        }
        return result;
    }

    // A file added to the lanes is the selection afterwards, so the keyboard can carry on from it.
    private async Task AddClipAsync(MediaPlacement placement)
    {
        EditResult result = await ShowAsync(_editor!.AddClipAsync(placement));
        if (result.Succeeded && result.Created.Count > 0)
        {
            Selection.SelectClip(placement.Track, ClipId.From(result.Created[0]));
        }
    }

    private Task ToggleAsync(TrackId id, Func<Track, Task<EditResult>> edit)
    {
        Track? track = _live?.Document?.Tracks.FirstOrDefault(candidate => candidate.Id == id);
        return track is null ? Task.CompletedTask : ShowAsync(edit(track));
    }

    private async Task HistoryAsync(Task<EditResult> step, string what)
    {
        EditResult result = await ShowAsync(step);
        if (result.Succeeded && !result.Changed)
        {
            Toasts.Show(ToastKind.Info, $"There is nothing to {what}.");
        }
    }

    // An edit the server refused says why; a refusal is an ordinary answer, not a failure of the page.
    private async Task<EditResult> ShowAsync(Task<EditResult> edit)
    {
        EditResult result = await edit;
        if (!result.Succeeded && result.Refusal is { } reason)
        {
            Toasts.Show(ToastKind.Error, reason);
        }
        return result;
    }

    private Task BeginRename(TrackId id)
    {
        Track? track = _live?.Document?.Tracks.FirstOrDefault(candidate => candidate.Id == id);
        if (track is not null)
        {
            _renaming = id;
            _name = track.Name;
            _renameError = null;
            Selection.SelectTrack(id);
        }
        return Task.CompletedTask;
    }

    private void EndRename(bool open)
    {
        if (!open)
        {
            _renaming = null;
        }
    }

    private async Task RenameAsync()
    {
        if (_renaming is not { } id)
        {
            return;
        }
        _busy = true;
        EditResult result = await _editor!.RenameTrackAsync(id, _name.Trim());
        _busy = false;
        if (_renaming != id)
        {
            // The dialog was closed while the request was on its way: its answer has no dialog to show it in, so it is a toast.
            if (!result.Succeeded && result.Refusal is { } refusal)
            {
                Toasts.Show(ToastKind.Error, refusal);
            }
            return;
        }
        _renameError = result.Refusal;
        if (result.Succeeded)
        {
            _renaming = null;
        }
    }

    // A key press from anywhere on the page but a text field or a dialog; true means it was a shortcut and is handled.
    // Playing does not edit the project, so the transport keys work while the project is read-only too.
    private bool TransportPress(KeyChord chord)
    {
        if (chord.Repeat && IsTransportKey(chord))
        {
            // A key held down is one press: the repeats are taken and do nothing.
            return true;
        }
        if (Shortcuts.PlayPause.Matches(chord))
        {
            _ = InvokeAsync(Playback.TogglePlayAsync);
        }
        else if (Shortcuts.Stop.Matches(chord))
        {
            Playback.Stop();
        }
        else if (Shortcuts.ToStart.Matches(chord))
        {
            Playback.Seek(0);
        }
        else if (Shortcuts.ToEnd.Matches(chord))
        {
            Playback.Seek(Playback.ContentEnd);
        }
        else if (Shortcuts.SeekBack.Matches(chord))
        {
            Playback.Seek(Playback.Position - Playback.BarSeconds);
        }
        else if (Shortcuts.SeekForward.Matches(chord))
        {
            Playback.Seek(Playback.Position + Playback.BarSeconds);
        }
        else if (Shortcuts.ToggleLoop.Matches(chord))
        {
            Playback.SetLoop(!Playback.Looping);
        }
        else if (Shortcuts.ToggleClick.Matches(chord) && _live?.Document is { } document && _actions.CanEdit)
        {
            _ = InvokeAsync(() => _actions.SetMetronome(!document.Metronome));
        }
        else
        {
            return false;
        }
        return true;
    }

    private static bool IsTransportKey(KeyChord chord) =>
        Shortcuts.PlayPause.Matches(chord) || Shortcuts.Stop.Matches(chord) || Shortcuts.ToStart.Matches(chord)
        || Shortcuts.ToEnd.Matches(chord) || Shortcuts.SeekBack.Matches(chord) || Shortcuts.SeekForward.Matches(chord)
        || Shortcuts.ToggleLoop.Matches(chord) || Shortcuts.ToggleClick.Matches(chord);

    private void ShowHelp() => _help = true;

    private bool Press(KeyChord chord)
    {
        // The browser reports the printed question mark. Some layouts need Shift to type it.
        if (Shortcuts.Help.Matches(chord with { Shift = false }))
        {
            if (!chord.Repeat)
            {
                _ = InvokeAsync(() =>
                {
                    ShowHelp();
                    StateHasChanged();
                });
            }
            return true;
        }

        if (DrumKeys.Handle(chord))
        {
            return true;
        }

        // Escape ends a pass that is recording without committing it; the transport keeps playing.
        if (chord.Key == "Escape" && Recorder.Passing)
        {
            Recorder.Drop();
            return true;
        }

        if (RollKeys.Route(chord, TransportPress))
        {
            return true;
        }
        if (!_actions.CanEdit)
        {
            return false;
        }
        bool history = Shortcuts.Undo.Matches(chord) || Shortcuts.Redo.Matches(chord) || Shortcuts.RedoAlternate.Matches(chord);
        // A press is down on a clip, a word or a point, or an edit of the roll is on its way: undoing now would take back a step under it.
        // A grab that a pass records is held the same way (D86). So history waits.
        bool grabbing = Drags.Current is not null || Lanes.HoldsHistory || Recorder.Holding;
        if (history && HistoryGate.Waits(grabbing, RollDrags.Busy, LyricsDrags.Busy, DrumDrags.Busy))
        {
            return true;
        }
        if (ArrangementKeys.Handle(chord))
        {
            return true;
        }
        if (Shortcuts.Undo.Matches(chord))
        {
            _ = InvokeAsync(() => _actions.Undo());
        }
        else if (Shortcuts.Redo.Matches(chord) || Shortcuts.RedoAlternate.Matches(chord))
        {
            _ = InvokeAsync(() => _actions.Redo());
        }
        else if (Shortcuts.AddMarker.Matches(chord))
        {
            // A held key is one press: the repeats would only be refused, as a marker already stands at the playhead.
            if (!chord.Repeat)
            {
                double playhead = Playback.Position;
                _ = InvokeAsync(() => _actions.Timeline.AddMarker(playhead));
            }
        }
        else if (Shortcuts.AddMidiClip.Matches(chord) && Drags.Current is null && !RollDrags.Busy
            && Selection.Track is { } target
            && _live?.Document?.Tracks.Any(candidate => candidate.Id == target && candidate.Kind == TrackKind.Instrument) == true)
        {
            _ = InvokeAsync(() => AddMidiClipAsync(target));
        }
        else if ((Shortcuts.MidiClipLonger.Matches(chord) || Shortcuts.MidiClipShorter.Matches(chord))
            && Drags.Current is null && !RollDrags.Busy && Selection.Clip is { } open
            && _live?.Document is { } document && MidiClipPlan.Find(document, open) is not null)
        {
            int bars = Shortcuts.MidiClipLonger.Matches(chord) ? 1 : -1;
            _ = InvokeAsync(() => _actions.Midi.StepLength(open, bars));
        }
        else if (Shortcuts.AutomationToggle.Matches(chord) && Selection.Track is { } chosen && _actions.CanEdit
            && _live?.Document?.Tracks.FirstOrDefault(track => track.Id == chosen) is { } lanes)
        {
            _ = InvokeAsync(() => _actions.Automation.SetView(lanes.Id, !lanes.View.AutomationVisible, null));
        }
        else if (Shortcuts.OpenEffects.Matches(chord) && Selection.Track is { } selected)
        {
            _ = InvokeAsync(() => Effects.Open(selected, null));
        }
        else if (Shortcuts.RenameTrack.Matches(chord) && Selection.Track is { } track)
        {
            _ = InvokeAsync(async () =>
            {
                await BeginRename(track);
                StateHasChanged();
            });
        }
        else
        {
            return false;
        }
        return true;
    }
}
