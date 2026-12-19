using AudioLab.Core.Model;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>Chooses a local separator and outputs for the selected audio clip.</summary>
public sealed partial class StemsPanel : IDisposable
{
    private readonly CancellationTokenSource _panel = new();
    private StemModels? _inventory;
    private string? _error;
    private bool _busy;
    private string? _model;
    private readonly HashSet<string> _outputs = new(StringComparer.Ordinal);

    /// <summary>The current project.</summary>
    [Parameter, EditorRequired]
    public ProjectDocument Document { get; set; } = null!;

    /// <summary>The live session's operations and current processing status.</summary>
    [Parameter, EditorRequired]
    public SessionActions Actions { get; set; } = null!;

    [Inject]
    private SessionSelection Selection { get; set; } = default!;

    [Inject]
    private MediaApi Api { get; set; } = default!;

    private AudioClip? Selected => Selection.Clip is { } id ? LyricsTiming.Find(Document, id)?.Clip : null;

    private IEnumerable<StemModel> Available => _inventory?.Models.Where(model => model.CheckpointPresent) ?? [];

    private StemModel? Current => Available.FirstOrDefault(model => model.Id == _model);

    private string? BusyReason => Actions.SeparationStatus ?? (_busy ? "Checking separation models." : null);

    private string? Block => BusyReason ?? (!Actions.CanEdit || Actions.Separate is null ? Actions.Reason ?? "Not connected."
        : Selected is null ? "Select an audio clip to separate."
        : _outputs.Count == 0 ? "Choose at least one output." : null);

    private string Status => BusyReason ?? (_inventory switch
    {
        { Desktop: false } => "Local stem separation is available only in the desktop app.",
        { Models.Count: 0 } => "The engine has no supported separation models.",
        { RootConfigured: false } => "Set AudioLab:ModelsRoot to the folder containing Audio/fx/demucs and restart AudioLab.",
        { } list when list.Models.Any(model => model.CheckpointPresent) =>
            Block ?? $"Separate the visible part of “{Selected?.Name}” into new tracks and mute the original. Undo restores the mix.",
        _ => "Place a listed model in Audio/fx/demucs as a .th or .safetensors file, then refresh. For example, htdemucs.th.",
    });

    /// <inheritdoc />
    protected override Task OnInitializedAsync()
    {
        Selection.Changed += OnSelection;
        return RefreshAsync();
    }

    private void OnSelection() => _ = InvokeAsync(StateHasChanged);

    private void Choose(StemModel model)
    {
        _model = model.Id;
        _outputs.Clear();
        _outputs.UnionWith(model.Sources);
    }

    private void Karaoke()
    {
        _outputs.Clear();
        _outputs.UnionWith(["vocals", "instrumental"]);
    }

    private void ToggleOutput(string name)
    {
        if (!_outputs.Add(name))
        {
            _outputs.Remove(name);
        }
        else if (name == "instrumental")
        {
            _outputs.RemoveWhere(item => item is not ("vocals" or "instrumental"));
        }
        else if (name != "vocals")
        {
            _outputs.Remove("instrumental");
        }
    }

    private Task RunAsync()
    {
        if (Block is null && Current is { } model && Selected is { } clip && Actions.Separate is { } separate)
        {
            string[] outputs = [.. model.Sources.Append("instrumental").Where(_outputs.Contains)];
            return separate(clip, model.Id, outputs);
        }
        return Task.CompletedTask;
    }

    private async Task RefreshAsync()
    {
        if (_busy)
        {
            return;
        }
        _busy = true;
        _error = null;
        _inventory = null;
        try
        {
            _inventory = await Api.StemModelsAsync(_panel.Token);
            if (Current is null && Available.FirstOrDefault() is { } model)
            {
                Choose(model);
            }
        }
        catch (OperationCanceledException) when (_panel.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception) when (exception is ApiException or HttpRequestException or TimeoutException)
        {
            _error = "Could not check separation models. Refresh to try again.";
        }
        finally
        {
            _busy = false;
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
