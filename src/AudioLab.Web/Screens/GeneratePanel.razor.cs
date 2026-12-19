using AudioLab.Core.Model;
using AudioLab.Web.Services;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>Generation stays docked alongside whichever selection tool is open.</summary>
public sealed partial class GeneratePanel : IDisposable
{
    private readonly CancellationTokenSource _panel = new();
    private CancellationTokenSource? _generation;
    private string? _status;
    private string? _setup;
    private string? _error;
    private string _model = string.Empty;
    private IReadOnlyList<SpeechVoice> _voices = [];
    private IReadOnlyList<SpeechVoice> _packs = [];
    private VoiceSettings _options = new(string.Empty);
    private VoiceSettings _draft = new(string.Empty);
    private string _text = string.Empty;
    private bool _busy;
    private bool _placing;
    private bool _open;

    /// <summary>The current session's tracks.</summary>
    [Parameter, EditorRequired]
    public ProjectDocument Document { get; set; } = null!;

    /// <summary>The selected track, if any.</summary>
    [Parameter]
    public TrackId? Selected { get; set; }

    /// <summary>What this session can edit.</summary>
    [Parameter, EditorRequired]
    public SessionActions Actions { get; set; } = null!;

    [Inject]
    private MediaApi Api { get; set; } = default!;

    [Inject]
    private PlaybackService Playback { get; set; } = default!;

    private Track? Target => Document.Tracks.FirstOrDefault(track => track.Id == Selected && track.Kind == TrackKind.Audio);

    private string Destination => Pad ? "New pad in Drums."
        : Target is { } track ? $"At the playhead on “{track.Name}”." : "At the playhead on a new track.";

    private string? Block => _status ?? (!Actions.CanEdit || Actions.PlaceGenerated is null ? Actions.Reason ?? "Not connected."
        : Speech ? string.IsNullOrWhiteSpace(_text) ? "Enter some text to speak." : _useClip ? ReferenceProblem : null
        : Pad && Actions.AddPad is null ? "Pad creation is unavailable."
        : Pad && Document.BeatPattern.Lanes.Count >= ProjectLimits.MaxBeatLanes ? "The drum pattern is full."
        : string.IsNullOrWhiteSpace(Description) ? "Enter a description." : Settings.Error(_maxSeconds, StepLimit));

    /// <inheritdoc />
    protected override Task OnInitializedAsync()
    {
        Selection.Changed += OnSelection;
        return RefreshAsync();
    }

    private void OpenOptions()
    {
        _draft = _options;
        _open = true;
    }

    private void SetOpen(bool open) => _open = open;

    private void Choose(string id) => _draft = _draft with { Voice = id, Blend = _draft.Blend == id ? null : _draft.Blend };

    private void Mix(string? blend) => _draft = _draft with { Blend = blend };

    private void SetSpeed(string speed) => _draft = _draft with { Speed = speed };

    private void SetPercent(string percent) => _draft = _draft with { Percent = percent };

    private void Apply()
    {
        if (_draft.Error is null)
        {
            _options = _draft;
            _open = false;
        }
    }

    private async Task RefreshAsync()
    {
        if (_busy)
        {
            return;
        }
        _busy = true;
        _error = null;
        _status = "Checking models…";
        _setup = null;
        _maxSeconds = 0;
        _speech = null;
        _voices = [];
        try
        {
            if (!Speech)
            {
                _sounds.Models = [];
                _sounds.Models = await Api.SoundModelsAsync(_panel.Token);
                ReadSound();
                return;
            }
            SpeechInventory inventory = await Api.SpeechVoicesAsync(_panel.Token);
            _speech = inventory;
            _voices = inventory.Voices;
            _packs = inventory.BlendVoices;
            _model = inventory.Model;
            _setup = inventory.Setup;
            if (_voices.Count > 0 && !_voices.Any(voice => voice.Id == _options.Voice))
            {
                _options = new VoiceSettings(_voices[0].Id);
            }
            if (!_packs.Any(voice => voice.Id == _options.Blend))
            {
                _options = _options with { Blend = null };
            }
        }
        catch (OperationCanceledException) when (_panel.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception) when (exception is ApiException or HttpRequestException or TimeoutException)
        {
            _error = "Could not check models. Refresh to try again.";
        }
        finally
        {
            _busy = false;
            _status = null;
        }
    }

    private Task CancelAsync() => _placing || _generation is null ? Task.CompletedTask : _generation.CancelAsync();

    private async Task GenerateAsync()
    {
        if (_busy || !Ready || Block is not null || Actions.PlaceGenerated is not { } place)
        {
            return;
        }
        TrackId? track = Target?.Id;
        Func<MediaSummary, string, Task>? addPad = Pad ? Actions.AddPad : null;
        double start = Math.Max(0, Playback.Position);
        GenerateSound? sound = Speech ? null : SoundRequest(start);
        if (sound is { Prompt.Length: > GenerateSound.MaxPrompt })
        {
            _error = "Shorten the description to leave room for the tempo.";
            return;
        }
        using CancellationTokenSource request = CancellationTokenSource.CreateLinkedTokenSource(_panel.Token);
        _generation = request;
        _status = Speech ? "Generating speech…" : "Generating audio…";
        _error = null;
        _busy = true;
        try
        {
            MediaSummary file = sound is null
                ? await Api.GenerateSpeechAsync(SpeechRequest(), request.Token)
                : await Api.GenerateSoundAsync(sound, request.Token);
            request.Token.ThrowIfCancellationRequested();
            _placing = true;
            _status = "Adding audio to the session…";
            StateHasChanged();
            if (addPad is not null && sound is not null)
            {
                await addPad(file, sound.Prompt);
            }
            else
            {
                await place(file, track, start);
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            _error = "Generation canceled. The model may take time to stop.";
        }
        catch (Exception exception) when (exception is ApiException or IOException or HttpRequestException or TimeoutException)
        {
            _error = FailureText.Of(exception);
        }
        finally
        {
            _generation = null;
            _status = null;
            _busy = false;
            _placing = false;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Selection.Changed -= OnSelection;
        _panel.Cancel();
        _panel.Dispose();
    }
}
