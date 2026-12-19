using System.Globalization;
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
    private string? _error;
    private string _source = string.Empty;
    private bool _open;
    private CancellationTokenSource? _render;

    /// <summary>The selected audio clip.</summary>
    [Parameter, EditorRequired]
    public AudioClip Clip { get; set; } = null!;

    /// <summary>Runs the bounded analysis against the selected media file.</summary>
    [Parameter, EditorRequired]
    public Func<AudioClip, CancellationToken, Task<TempoEstimate>> Estimate { get; set; } = null!;

    /// <summary>The tempo in force at the clip start.</summary>
    [Parameter]
    public double TargetBpm { get; set; }

    /// <summary>Creates a render and replaces the source as one undoable project command.</summary>
    [Parameter]
    public Func<AudioClip, double, double, CancellationToken, Task<EditResult>>? Conform { get; set; }

    private string Description => FormattableString.Invariant($"Match the visible audio to {TargetBpm:0.##} BPM at the clip start. ")
        + "The original stays in Media. Replacing the audio clears lyrics on this clip and linked vocal stems.";

    private double Source => double.TryParse(_source, NumberStyles.Float, CultureInfo.InvariantCulture, out double bpm) ? bpm : double.NaN;

    private string? Reason => _busy ? "Rendering the selection. Cancel to stop waiting."
        : !double.IsFinite(Source) || Source is < 20 or > 400 ? "Enter the current tempo from 20 to 400 BPM."
        : Math.Abs(TargetBpm / Source - 1) < 0.001 ? "The clip already matches the target tempo."
        : TargetBpm / Source is < 0.25 or > 4 ? "The new tempo must be between a quarter and four times the original." : null;

    private void Open()
    {
        _error = null;
        _open = true;
    }

    private void SetOpen(bool open)
    {
        _open = open;
        if (!open)
        {
            _render?.Cancel();
        }
    }

    private void Enter(string value)
    {
        _source = value;
        _error = null;
    }

    private async Task ConformAsync()
    {
        if (!_open || Reason is not null || Conform is null)
        {
            return;
        }
        using CancellationTokenSource render = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _render = render;
        _busy = true;
        _error = null;
        try
        {
            EditResult result = await Conform(Clip, Source, TargetBpm, render.Token);
            _error = result.Refusal;
            _open = _open && !result.Succeeded;
        }
        catch (OperationCanceledException) when (render.IsCancellationRequested)
        {
            // Closing the dialog or changing clips supersedes the render.
        }
        catch (Exception exception) when (exception is ApiException or IOException or HttpRequestException or TimeoutException)
        {
            _error = FailureText.Of(exception);
        }
        finally
        {
            _busy = false;
            _render = null;
        }
    }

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
            _source = result.Bpm?.ToString("0.###", CultureInfo.InvariantCulture) ?? string.Empty;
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
