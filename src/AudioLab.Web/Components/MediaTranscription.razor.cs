using AudioLab.Core.Model;
using AudioLab.Core.Transcription;
using AudioLab.Web.Services;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Components;

/// <summary>Follows one media job at a time. Dismissing the dialog ends the read, never the job.</summary>
public sealed partial class MediaTranscription : IDisposable
{
    private const int PageSize = 25;
    private const string SelectFile = "Select an audio file in Media first.";
    private static readonly TimeSpan _poll = TimeSpan.FromSeconds(1);
    private CancellationTokenSource? _request;
    private MediaSummary? _target;
    private TranscriptionStatus? _status;
    private TranscriptDocument? _document;
    private int _first;
    private string? _error;
    private bool _busy;

    /// <summary>The selection when the user opens the dialog. Changing it later cannot redirect a running command.</summary>
    [Parameter]
    public MediaSummary? File { get; set; }

    [Inject]
    private TranscriptionApi Api { get; set; } = default!;

    private bool Active => _status?.State is TranscriptionState.Running or TranscriptionState.Queued;

    private bool CanStart => (_error is null && _status is null)
        || _status?.State is TranscriptionState.Cancelled or TranscriptionState.Failed or TranscriptionState.Done;

    private string StartLabel => _status is null ? "Transcribe file" : "Transcribe with selected model";

    private string Message => _busy ? "Contacting the server." : _status switch
    {
        null => _error is null ? "No transcription yet. Transcribe the entire file with your selected speech model." : string.Empty,
        { CancelRequested: true, State: TranscriptionState.Running } => "Stopping after the current audio window.",
        { State: TranscriptionState.Queued } => "Queued. You can close this dialog and return later.",
        { State: TranscriptionState.Running } job => $"Transcribing. {job.ChunksDone} of {job.Chunks} windows complete.",
        { State: TranscriptionState.Failed } job => job.Reason ?? "Transcription failed.",
        { State: TranscriptionState.Paused } => "Paused. Resume from the last saved window.",
        { State: TranscriptionState.Cancelled } => "Cancelled. Resume to continue with the original model.",
        { StrippedCharacters: > 0 } job => $"Completed. The model output was shortened by {job.StrippedCharacters} characters.",
        _ => "Completed."
    };

    private bool LastPage => _document is null || _first + PageSize >= _document.Segments.Count;

    private string PageText => _document is null ? string.Empty : $"{_first + 1}–{Math.Min(_first + PageSize, _document.Segments.Count)} "
        + $"of {_document.Segments.Count}";

    private static string Stamp(TranscriptSegment segment) => FormattableString.Invariant($"{segment.Start:0.##}–{segment.End:0.##} s");

    private void Previous() => _first = Math.Max(0, _first - PageSize);

    private void Next()
    {
        if (!LastPage)
        {
            _first += PageSize;
        }
    }

    private Task OpenAsync()
    {
        _target = File;
        _status = null;
        return RefreshAsync();
    }

    private void SetOpen(bool open)
    {
        if (!open)
        {
            Close();
        }
    }

    private void Close()
    {
        _target = null;
        _request?.Cancel();
        _document = null;
    }

    private Task RefreshAsync() => FollowAsync(null);

    private Task StartAsync() => FollowAsync(Api.StartAsync);

    private Task CancelAsync() => FollowAsync(Api.CancelAsync);

    private Task ResumeAsync() => FollowAsync(Api.ResumeAsync);

    private async Task FollowAsync(Func<string, CancellationToken, Task<TranscriptionStatus>>? command)
    {
        if (_target is not { } file)
        {
            return;
        }
        _request?.Cancel();
        using CancellationTokenSource read = new();
        _request = read;
        CancellationToken token = read.Token;
        _busy = true;
        _error = null;
        _document = null;
        _first = 0;
        try
        {
            while (true)
            {
                TranscriptionStatus? status = command is null ? await Api.StatusAsync(file.Id, token) : await command(file.Id, token);
                token.ThrowIfCancellationRequested();
                _status = status;
                if (status?.State == TranscriptionState.Done)
                {
                    TranscriptDocument document = await Api.TranscriptAsync(file.Id, file.Sha256, token);
                    token.ThrowIfCancellationRequested();
                    _document = document;
                }
                if (!Active)
                {
                    return;
                }
                command = null;
                _busy = false;
                StateHasChanged();
                await Task.Delay(_poll, token);
            }
        }
        catch (Exception exception) when (exception is ApiException or HttpRequestException or OperationCanceledException)
        {
            if (!token.IsCancellationRequested)
            {
                _error = exception is ApiException ? exception.Message : "The server did not respond. Refresh to check the job.";
            }
        }
        finally
        {
            if (ReferenceEquals(_request, read))
            {
                _request = null;
                _busy = false;
            }
        }
    }

    /// <inheritdoc />
    public void Dispose() => Close();
}
