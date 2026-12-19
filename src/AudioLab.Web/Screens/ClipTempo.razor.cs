using AudioLab.Core.Model;
using AudioLab.Web.Services;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>Estimates the source tempo on request. A change of excerpt cancels this component and discards the result.</summary>
public sealed partial class ClipTempo : IDisposable
{
    private readonly CancellationTokenSource _lifetime = new();
    private string? _message;
    private bool _busy;

    /// <summary>The selected audio clip.</summary>
    [Parameter, EditorRequired]
    public AudioClip Clip { get; set; } = null!;

    /// <summary>Runs the bounded analysis against the selected media file.</summary>
    [Parameter, EditorRequired]
    public Func<AudioClip, CancellationToken, Task<TempoEstimate>> Estimate { get; set; } = null!;

    /// <inheritdoc />
    public void Dispose()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
    }

    private async Task DetectAsync()
    {
        if (_busy)
        {
            return;
        }
        _busy = true;
        _message = null;
        try
        {
            TempoEstimate result = await Estimate(Clip, _lifetime.Token);
            _message = result.Bpm is { } bpm ? FormattableString.Invariant($"About {bpm:0.#} BPM") : "No clear pulse found.";
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // The selection changed.
        }
        catch (ApiException exception)
        {
            _message = exception.Message;
        }
        catch (Exception exception) when (exception is IOException or HttpRequestException or TimeoutException or InvalidDataException)
        {
            _message = "Could not analyze this audio. Try again.";
        }
        finally
        {
            _busy = false;
        }
    }
}
