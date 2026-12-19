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
    private string _language = "en";
    private bool _translate;
    private string? _optionsError;

    private bool Changed => _error is null && _status is { } status && SpeechModelCatalog.Multilingual(status.Model)
        && (_language != (status.Options?.Language ?? "en") || _translate != (status.Options?.Translate ?? false));

    [Inject]
    private MediaApi Api { get; set; } = default!;

    private string? PendingReason => Changed ? "Save or cancel the current options first." : null;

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
            string task = _status.Options?.Translate == true ? "translate to English" : "transcribe";
            string language = _status.Options?.Language ?? "en";
            return $"New jobs use {_status.Model} to {task} (source {language}). Existing jobs keep their settings.";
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

    private void ToggleTranslation() => _translate = !_translate;

    private Task ConfirmAsync()
    {
        if (Changed && _status is { } status)
        {
            return RequestAsync(status.Model, options: new SpeechOptions(_language, _translate));
        }
        Close();
        return Task.CompletedTask;
    }

    // Closing the dialog never interrupts a write. Wait for its result before the next read.
    private async Task RequestAsync(string? model, bool? automatic = null, SpeechOptions? options = null)
    {
        if (_busy)
        {
            return;
        }
        _busy = true;
        _error = null;
        _optionsError = null;
        if (model is null && automatic is null)
        {
            _status = null;
        }
        try
        {
            _status = (model, automatic, options) switch
            {
                (_, { } enabled, _) => await Api.SetAutomaticAsync(enabled, _page.Token),
                ({ } id, _, { } settings) => await Api.ChooseSpeechOptionsAsync(id, settings, _page.Token),
                ({ } id, _, _) => await Api.ChooseSpeechModelAsync(id, _page.Token),
                _ => await Api.SpeechModelAsync(_page.Token),
            };
            _language = _status.Options?.Language ?? "en";
            _translate = _status.Options?.Translate ?? false;
        }
        catch (OperationCanceledException) when (_page.IsCancellationRequested)
        {
        }
        catch (ApiException exception) when (options is not null && exception.Status == System.Net.HttpStatusCode.UnprocessableEntity)
        {
            _optionsError = exception.Message;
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
