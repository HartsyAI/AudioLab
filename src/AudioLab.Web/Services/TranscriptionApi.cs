using System.Net;
using AudioLab.Core.Transcription;

namespace AudioLab.Web.Services;

/// <summary>The media transcription routes (D97). Only a status read treats a missing job as a new file.</summary>
public sealed class TranscriptionApi(HttpClient http)
{
    /// <summary>Reads a job without triggering inference. A deleted file also answers 404, so start checks ownership again.</summary>
    public async Task<TranscriptionStatus?> StatusAsync(string media, CancellationToken token)
    {
        try
        {
            return await JobAsync(media, HttpMethod.Get, string.Empty, token);
        }
        catch (ApiException exception) when (exception.Status == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    /// <summary>Starts or finds a job under the user's selected speech model.</summary>
    public Task<TranscriptionStatus> StartAsync(string media, CancellationToken token)
        => JobAsync(media, HttpMethod.Post, string.Empty, token);

    /// <summary>Stops at the next checkpoint. The returned job can still be running.</summary>
    public Task<TranscriptionStatus> CancelAsync(string media, CancellationToken token)
        => JobAsync(media, HttpMethod.Post, "/cancel", token);

    /// <summary>Continues the saved job using its original model and checkpoints.</summary>
    public Task<TranscriptionStatus> ResumeAsync(string media, CancellationToken token)
        => JobAsync(media, HttpMethod.Post, "/resume", token);

    /// <summary>Reads a validated transcript of the selected audio, with times in file seconds.</summary>
    public async Task<TranscriptDocument> TranscriptAsync(string media, string sha256, CancellationToken token)
    {
        using HttpResponseMessage response = await http.GetAsync($"{Address(media)}/transcript", token);
        await ApiAnswers.EnsureAsync(response, token);
        TranscriptDocument document = await ApiAnswers.ReadAsync(response, TranscriptJsonContext.Default.TranscriptDocument, token);
        if (document.Media != media || document.Sha256 != sha256 || TranscriptRules.DocumentProblems(document).Count > 0)
        {
            throw new ApiException(response.StatusCode, "The transcript does not match this audio or has invalid contents.");
        }
        return document;
    }

    private async Task<TranscriptionStatus> JobAsync(string media, HttpMethod method, string suffix, CancellationToken token)
    {
        using HttpRequestMessage request = new(method, $"{Address(media)}/transcription{suffix}");
        using HttpResponseMessage response = await http.SendAsync(request, token);
        await ApiAnswers.EnsureAsync(response, token);
        TranscriptionStatus status = await ApiAnswers.ReadAsync(response, TranscriptJsonContext.Default.TranscriptionStatus, token);
        if (status.Media != media || !Enum.IsDefined(status.State) || status.ChunksDone < 0 || status.ChunksDone > status.Chunks)
        {
            throw new ApiException(response.StatusCode, "The server returned an invalid transcription status.");
        }
        return status;
    }

    private static string Address(string media)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(media);
        return $"api/media/{Uri.EscapeDataString(media)}";
    }
}
