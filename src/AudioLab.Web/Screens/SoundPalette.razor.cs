using System.Globalization;
using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Web.Components;
using AudioLab.Web.Media;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>Auditions generated clips before adding them to a track or the drum pattern.</summary>
public sealed partial class SoundPalette : IDisposable
{
    private static readonly SegmentItem[] _kinds =
        [new("sound", "Sound effect", Label: "Sound"), new("loop", "Loop with project tempo", Label: "Loop")];
    private static readonly SegmentItem[] _counts =
        [new("1", "One sound", Label: "×1"), new("2", "Two sounds", Label: "×2"), new("3", "Three sounds", Label: "×3")];

    private readonly SoundChoices _sounds = new();
    private readonly List<PaletteSound> _results = [];
    private readonly CancellationTokenSource _panel = new();
    private CancellationTokenSource? _job;
    private string _kind = "sound";
    private string _count = "2";
    private string _seconds = "4";
    private string _prompt = string.Empty;
    private string? _status;
    private string? _error;
    private bool _open;
    private bool _previewing;

    /// <summary>The current project, including the grid and tempo at the playhead.</summary>
    [Parameter, EditorRequired]
    public ProjectDocument Document { get; set; } = null!;

    /// <summary>Places a completed sound without regenerating it.</summary>
    [Parameter, EditorRequired]
    public SessionActions Actions { get; set; } = null!;

    /// <summary>Why generation is already busy outside this dialog.</summary>
    [Parameter]
    public string? Reason { get; set; }

    [Inject]
    private MediaApi Api { get; set; } = default!;

    [Inject]
    private MediaLibrary Library { get; set; } = default!;

    [Inject]
    private PlaybackService Playback { get; set; } = default!;

    private SoundInventory? Model => _sounds.Selected(_kind == "loop");

    private string DurationLabel => Model is { } model ? $"Seconds (1 to {model.MaxSeconds})" : "Seconds";

    private void ChooseSound(string id)
    {
        _sounds.Choose(_kind == "loop", id);
        _error = null;
    }

    private string? EditBlock => _status ?? (!Actions.CanEdit || Actions.PlaceGenerated is null ? Actions.Reason ?? "Not connected." : null);

    private string? PadBlock => EditBlock ?? (Actions.AddPad is null ? "Pad creation is unavailable."
        : Document.BeatPattern.Lanes.Count >= ProjectLimits.MaxBeatLanes ? "The drum pattern is full." : null);

    private string? PreviewBlock => !Playback.Available || Playback.Phase == PlaybackPhase.Starting ? "The audio engine is not ready." : null;

    private string? JobBlock(SoundInventory? model) => EditBlock ?? Reason
        ?? (model is null ? "Reopen the palette to check the model." : model.Setup);

    private string? VariationBlock(GenerateSound request) => JobBlock(_sounds.Models.FirstOrDefault(item => item.Model == request.Model));

    private string? Hint => Model?.Setup ?? (_kind == "loop" ? "Loop adds the project tempo as a hint. The model may not repeat seamlessly." : null);

    private SoundSettings Settings => new(_seconds, Tempo: _kind == "loop");

    private string? Block => JobBlock(Model) ?? (string.IsNullOrWhiteSpace(_prompt) ? "Describe a sound first." : Settings.Error(Model!.MaxSeconds));

    private string? Missing(PaletteSound sound) => Library.State == LibraryState.Ready && Library.Find(sound.File.Id) is null
        ? "The file is no longer in Media." : null;

    private void SetPrompt(string prompt) => _prompt = prompt;

    private async Task OpenAsync()
    {
        if (_open || _status is not null)
        {
            return;
        }
        _open = true;
        _sounds.Models = [];
        _error = null;
        _status = "Checking sound engines…";
        try
        {
            _sounds.Models = await Api.SoundModelsAsync(_panel.Token);
            if (_results.Count > 0)
            {
                await Library.RefreshAsync(_panel.Token);
            }
        }
        catch (OperationCanceledException) when (_panel.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception) when (exception is ApiException or HttpRequestException or TimeoutException)
        {
            _error = FailureText.Of(exception);
        }
        finally
        {
            _status = null;
        }
    }

    private void SetOpen(bool open)
    {
        _open = open;
        if (!open)
        {
            _job?.Cancel();
            StopPreview();
        }
    }

    private void Close() => SetOpen(false);

    private Task CancelAsync() => _job?.CancelAsync() ?? Task.CompletedTask;

    private Task StartAsync()
    {
        if (Block is not null || Model is not { } model)
        {
            return Task.CompletedTask;
        }
        double bpm = TempoMap.From(Document).BpmAt(Playback.Position);
        GenerateSound request = Settings.Request(model.Model, _prompt, bpm, Document.TimeSignature.Numerator);
        return RunAsync(request, int.Parse(_count, CultureInfo.InvariantCulture));
    }

    private async Task RunAsync(GenerateSound request, int count)
    {
        if (VariationBlock(request) is not null)
        {
            return;
        }
        if (request.Prompt.Length > GenerateSound.MaxPrompt)
        {
            _error = "Shorten the description to leave room for the tempo.";
            return;
        }
        using CancellationTokenSource job = CancellationTokenSource.CreateLinkedTokenSource(_panel.Token);
        _job = job;
        _error = null;
        StopPreview();
        try
        {
            for (int index = 0; index < count; index++)
            {
                job.Token.ThrowIfCancellationRequested();
                _status = $"Generating sound {index + 1} of {count}…";
                StateHasChanged();
                GenerateSound next = request.Seed is null ? request with { Seed = Random.Shared.Next() } : request;
                MediaSummary file = await Api.GenerateSoundAsync(next, job.Token);
                _results.Insert(0, new PaletteSound(next, file));
                if (_results.Count > 12)
                {
                    _results.RemoveAt(12);
                }
            }
        }
        catch (OperationCanceledException) when (job.IsCancellationRequested)
        {
            _error = "Canceled. Completed sounds stay in Media.";
        }
        catch (Exception exception) when (exception is ApiException or HttpRequestException or TimeoutException or IOException)
        {
            _error = FailureText.Of(exception);
        }
        finally
        {
            _job = null;
            if (!_panel.IsCancellationRequested)
            {
                // The placement controls read the library on render. Finish refreshing before enabling the newest result.
                _status = "Refreshing Media…";
                await Library.GeneratedAsync();
            }
            _status = null;
        }
    }

    private async Task PlaceAsync(PaletteSound sound, bool pad)
    {
        if ((pad ? PadBlock : EditBlock) is not null || Missing(sound) is not null)
        {
            return;
        }
        StopPreview();
        _status = pad ? "Adding a pad…" : "Adding a track…";
        _error = null;
        try
        {
            if (pad)
            {
                await Actions.AddPad!(sound.File, sound.Request.Prompt);
            }
            else
            {
                await Actions.PlaceGenerated!(sound.File, null, new GridSnap(Document).Place(Playback.Position));
            }
        }
        finally
        {
            _status = null;
        }
    }

    private async Task PreviewAsync(PaletteSound sound)
    {
        if (PreviewBlock is not null || Missing(sound) is not null)
        {
            return;
        }
        _previewing = true;
        await Playback.AuditionBeatAsync(Document, sound.Preview);
        _error = Playback.PreviewProblem ?? Playback.Problem;
    }

    private void StopPreview()
    {
        if (_previewing)
        {
            _previewing = false;
            Playback.StopBeat();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _panel.Cancel();
        _panel.Dispose();
        StopPreview();
    }
}
