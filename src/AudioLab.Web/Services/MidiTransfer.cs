using System.Globalization;
using System.Net.Http.Headers;
using AudioLab.Core.Api;
using AudioLab.Core.Model;

namespace AudioLab.Web.Services;

/// <summary>Transfers Standard MIDI Files through the project's MIDI routes (D49, D50).</summary>
public sealed class MidiTransfer(HttpClient http) : IMidiTransfer
{
    /// <inheritdoc />
    public string? Unavailable => null;

    /// <inheritdoc />
    public async Task<MidiImportResult> ImportAsync(
        ProjectId project,
        TrackId track,
        string name,
        double start,
        Stream file,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        string path = $"api/projects/{project.Value}/tracks/{track.Value}/midi";
        string query = $"start={Uri.EscapeDataString(start.ToString(CultureInfo.InvariantCulture))}&name={Uri.EscapeDataString(name)}";
        using StreamContent body = new(file);
        body.Headers.ContentType = new MediaTypeHeaderValue("audio/midi");
        try
        {
            using HttpResponseMessage response = await http.PostAsync($"{path}?{query}", body, cancellationToken);
            await ApiAnswers.EnsureAsync(response, cancellationToken);
            return await ApiAnswers.ReadAsync(response, ApiJsonContext.Default.MidiImportResult, cancellationToken);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new UploadInterruptedException(UploadInterruptedException.GaveUp, exception);
        }
        catch (HttpRequestException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new UploadInterruptedException(UploadInterruptedException.NoAnswer, exception);
        }
    }

    /// <inheritdoc />
    public Uri ExportAddress(ProjectId project, ClipId clip) =>
        new($"api/projects/{project.Value}/clips/{clip.Value}/midi", UriKind.Relative);
}
