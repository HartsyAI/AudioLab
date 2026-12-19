using System.Globalization;
using AudioLab.Core.Api;
using AudioLab.Core.Model;
using AudioLab.Web.Components;
using AudioLab.Web.Interop;
using AudioLab.Web.Services;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>Downloads the current project as a stereo mix or a ZIP of track and bus stems.</summary>
public sealed partial class ExportDialog : IDisposable
{
    private static readonly SegmentItem[] _outputs = [Choice("mix", "Stereo WAV"), Choice("stems", "Stems ZIP")];

    private static readonly SegmentItem[] _formats = [Choice("16", "16-bit"), Choice("24", "24-bit"), Choice("float", "32-bit float")];

    private static readonly SegmentItem[] _rates =
    [
        Choice("44100", "44.1 kHz"), Choice("48000", "48 kHz"), Choice("88200", "88.2 kHz"), Choice("96000", "96 kHz"),
    ];

    private string _output = "mix";
    private string _format = "24";
    private string _rate = "48000";
    private string _range = "song";
    private string _start = "0";
    private string _end = string.Empty;
    private bool _tail = true;
    private bool _open = true;
    private string? _error;
    private CancellationTokenSource? _pending;

    /// <summary>The open project to render.</summary>
    [Parameter, EditorRequired]
    public ProjectId Project { get; set; }

    /// <summary>The bounds of the current playback loop, in seconds.</summary>
    [Parameter]
    public (double Start, double End)? Loop { get; set; }

    /// <summary>The arrangement's time selection. Export always uses the full mix or all stems.</summary>
    [Parameter]
    public (double Start, double End)? Selection { get; set; }

    /// <summary>Removes the dialog after the native overlay closes.</summary>
    [Parameter]
    public EventCallback OnClose { get; set; }

    [Inject]
    private IExportDownload Download { get; set; } = default!;

    private bool Stems => _output == "stems";

    private string Confirm => _pending is not null ? "Rendering…" : Stems ? "Download ZIP" : "Download WAV";

    private string Description => Stems
        ? "Download separate WAV files for tracks and buses, with inserts and without master processing."
        : "Download the stereo mix with master processing.";

    private SegmentItem[] Ranges =>
    [
        Choice("song", "Whole song"),
        new("loop", "Loop", Label: "Loop", Reason: Loop is null ? "Enable looping on the transport first." : null),
        Choice("custom", "Time range"),
        .. Selection is null ? Array.Empty<SegmentItem>() : [Choice("selection", "Selection")],
    ];

    private (double Start, double? End) Bounds => _range switch
    {
        "loop" when Loop is { } loop => (loop.Start, loop.End),
        "selection" when Selection is { } span => (span.Start, span.End),
        "custom" when Seconds(_start, out double start) && Seconds(_end, out double end) && end > start => (start, end),
        "song" => (0, null),
        _ => (-1, null),
    };

    private string? RangeError => Bounds.Start >= 0 ? null : "Choose a valid range with an end after its start.";

    /// <inheritdoc />
    public void Dispose() => _pending?.Cancel();

    private static SegmentItem Choice(string id, string label) => new(id, label, Label: label);

    private static bool Seconds(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value) && value >= 0;

    private void ChangeOpen(bool open)
    {
        _open = open;
        if (!open)
        {
            _pending?.Cancel();
        }
    }

    private async Task ExportAsync()
    {
        if (_pending is not null || RangeError is not null)
        {
            return;
        }
        _error = null;
        using CancellationTokenSource cancel = new();
        _pending = cancel;
        try
        {
            ExportFormat format = _format switch
            {
                "16" => ExportFormat.Pcm16,
                "float" => ExportFormat.Float32,
                _ => ExportFormat.Pcm24,
            };
            (double start, double? end) = Bounds;
            ExportRequest request = new(format, SampleRate: int.Parse(_rate, CultureInfo.InvariantCulture), Start: start, End: end, Tail: _tail);
            await Download.SaveAsync(Project, Stems, request, cancel.Token);
            _open = false;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            _open = false;
        }
        catch (Exception exception) when (exception is ApiException or IOException or InvalidDataException)
        {
            _error = exception.Message;
        }
        finally
        {
            _pending = null;
        }
    }
}
