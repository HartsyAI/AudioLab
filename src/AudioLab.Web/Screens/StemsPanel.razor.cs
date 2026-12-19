using AudioLab.Core.Model;
using AudioLab.Web.Services;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>Checks local stem separation support on demand. Reading the list never starts inference.</summary>
public sealed partial class StemsPanel : IDisposable
{
    private readonly CancellationTokenSource _panel = new();
    private StemModels? _inventory;
    private string? _error;
    private bool _busy;

    [Inject]
    private MediaApi Api { get; set; } = default!;

    private string? BusyReason => _busy ? "Checking separation models." : null;

    private string Status => BusyReason ?? (_inventory switch
    {
        { Desktop: false } => "Local stem separation is available only in the desktop app.",
        { Models.Count: 0 } => "The engine has no supported separation models.",
        { RootConfigured: false } => "Set AudioLab:ModelsRoot to the folder containing Audio/fx/demucs and restart AudioLab.",
        { } list when list.Models.Any(model => model.CheckpointPresent) =>
            "Demucs runs on CPU. This check looks for files only and does not load the model.",
        _ => "Place a listed model in Audio/fx/demucs as a .th or .safetensors file, then refresh. For example, htdemucs.th.",
    });

    /// <inheritdoc />
    protected override Task OnInitializedAsync() => RefreshAsync();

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
        _panel.Cancel();
        _panel.Dispose();
    }
}
