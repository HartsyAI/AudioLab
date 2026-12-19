using AudioLab.Core.Transcription;
using AudioLab.Web.Services;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Components;

/// <summary>Shows installed speech models on demand. A choice affects only this user's future jobs (D98).</summary>
public sealed partial class SpeechModelPicker : IDisposable
{
    private readonly CancellationTokenSource _page = new();
    private SpeechModelStatus? _status;
    private string? _error;
    private bool _open;
    private bool _busy;

    [Inject]
    private MediaApi Api { get; set; } = default!;

    private string? BusyReason => !_busy ? null : _status is null ? "Loading speech models." : "Saving transcription settings.";

    private string? Description
    {
        get
        {
            if (_busy || _error is not null || _status is null)
            {
                return null;
            }
            if (_status.Installed.Count == 0)
            {
                return "No speech models are installed. Set AudioLab:Transcription:ModelsRoot on the server to the folder "
                    + "containing Audio/stt and restart AudioLab.";
            }
            if (!_status.Installed.Contains(_status.Model))
            {
                return $"The saved model {_status.Model} is unavailable. Choose an installed model for new transcriptions.";
            }
            return $"New transcriptions use {_status.Model}. Changing this setting leaves running jobs alone.";
        }
    }

    private void SetOpen(bool open) => _open = open;

    private void Close() => SetOpen(false);

    private Task OpenAsync()
    {
        _open = true;
        return RequestAsync(null);
    }

    private Task ChooseAsync(string model) => model == _status?.Model ? Task.CompletedTask : RequestAsync(model);

    // Closing the dialog never interrupts a write. Wait for its result before the next read.
    private async Task RequestAsync(string? model, bool? automatic = null)
    {
        if (_busy)
        {
            return;
        }
        _busy = true;
        _error = null;
        if (model is null && automatic is null)
        {
            _status = null;
        }
        try
        {
            _status = automatic is { } enabled
                ? await Api.SetAutomaticAsync(enabled, _page.Token)
                : model is null ? await Api.SpeechModelAsync(_page.Token) : await Api.ChooseSpeechModelAsync(model, _page.Token);
        }
        catch (OperationCanceledException) when (_page.IsCancellationRequested)
        {
        }
        catch (ApiException exception)
        {
            _error = exception.Message;
        }
        catch (Exception exception) when (exception is HttpRequestException or TimeoutException)
        {
            _error = "Could not reach the server. Refresh the list to check the saved model.";
        }
        finally
        {
            _busy = false;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _page.Cancel();
        _page.Dispose();
    }
}
