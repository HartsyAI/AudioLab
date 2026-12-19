using AudioLab.Core.Model;
using AudioLab.Web.Services;

namespace AudioLab.Web.Screens;

/// <summary>What the screen can do to the project's tempo, time signature and markers; every edit answers with what it came to.</summary>
public sealed class TimelineActions
{
    private const string NotAvailable = "Not available.";

    /// <summary>Sets the project tempo, in beats per minute.</summary>
    public Func<double, Task<EditResult>> SetTempo { get; init; } = _ => Task.FromResult(EditResult.Refused(NotAvailable));

    /// <summary>Adds a tempo change at an absolute time in seconds.</summary>
    public Func<double, double, Task<EditResult>> AddChange { get; init; } = (_, _) => Task.FromResult(EditResult.Refused(NotAvailable));

    /// <summary>Edits a tempo change in beats per minute.</summary>
    public Func<TempoChangeId, double, Task<EditResult>> ChangeBpm { get; init; } = (_, _) => Task.FromResult(EditResult.Refused(NotAvailable));

    /// <summary>Moves a tempo change to a new absolute time.</summary>
    public Func<TempoChangeId, double, Task<EditResult>> MoveChange { get; init; } = (_, _) => Task.FromResult(EditResult.Refused(NotAvailable));

    /// <summary>Removes a tempo change.</summary>
    public Func<TempoChangeId, Task<EditResult>> DeleteChange { get; init; } = _ => Task.FromResult(EditResult.Refused(NotAvailable));

    /// <summary>Sets the time signature: beats per bar, then the note value of a beat.</summary>
    public Func<int, int, Task<EditResult>> SetTimeSignature { get; init; } = (_, _) => Task.FromResult(EditResult.Refused(NotAvailable));

    /// <summary>Adds a marker at a time, in seconds.</summary>
    public Func<double, Task<EditResult>> AddMarker { get; init; } = _ => Task.FromResult(EditResult.Refused(NotAvailable));

    /// <summary>Renames a marker.</summary>
    public Func<MarkerId, string, Task<EditResult>> RenameMarker { get; init; } = (_, _) => Task.FromResult(EditResult.Refused(NotAvailable));

    /// <summary>Moves one marker to an absolute time.</summary>
    public Func<MarkerId, double, Task<EditResult>> MoveMarker { get; init; } = (_, _) => Task.FromResult(EditResult.Refused(NotAvailable));

    /// <summary>Sets the colour of one marker.</summary>
    public Func<MarkerId, string, Task<EditResult>> MarkerColor { get; init; } = (_, _) => Task.FromResult(EditResult.Refused(NotAvailable));

    /// <summary>Removes a marker.</summary>
    public Func<MarkerId, Task<EditResult>> RemoveMarker { get; init; } = _ => Task.FromResult(EditResult.Refused(NotAvailable));

    /// <summary>The actions of an editor; <paramref name="show"/> tells the user what a refusal said.</summary>
    public static TimelineActions For(SessionEditor editor, Func<Task<EditResult>, Task<EditResult>> show)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(show);
        return new TimelineActions
        {
            SetTempo = bpm => show(editor.SetTempoAsync(bpm)),
            AddChange = editor.AddTempoChangeAsync,
            ChangeBpm = editor.SetChangeBpmAsync,
            MoveChange = editor.MoveTempoChangeAsync,
            DeleteChange = editor.RemoveTempoChangeAsync,
            SetTimeSignature = (numerator, denominator) => show(editor.SetTimeSignatureAsync(numerator, denominator)),
            AddMarker = time => show(editor.AddMarkerAsync(time)),
            RenameMarker = (marker, name) => editor.RenameMarkerAsync(marker, name),
            MoveMarker = editor.MoveMarkerAsync,
            MarkerColor = editor.SetMarkerColorAsync,
            RemoveMarker = marker => show(editor.RemoveMarkerAsync(marker)),
        };
    }
}
