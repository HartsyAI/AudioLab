using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Web.Services;

namespace AudioLab.Web.Screens;

/// <summary>What the session screen can do to the sections; every edit answers with what it came to, so a caller can follow it.</summary>
public sealed class SectionActions
{
    private const string NotAvailable = "Not available.";

    /// <summary>Adds a section that starts at a time, in seconds.</summary>
    public Func<double, Task<EditResult>> Add { get; init; } = _ => Task.FromResult(EditResult.Refused(NotAvailable));

    /// <summary>Renames a section.</summary>
    public Func<SectionId, string, Task<EditResult>> Rename { get; init; } = (_, _) => Task.FromResult(EditResult.Refused(NotAvailable));

    /// <summary>Sets one edge or moves a section.</summary>
    public Func<SectionId, SectionEdit, double, Task<EditResult>> Span { get; init; } =
        (_, _, _) => Task.FromResult(EditResult.Refused(NotAvailable));

    /// <summary>Applies a section colour.</summary>
    public Func<SectionId, string, Task<EditResult>> Color { get; init; } = (_, _) => Task.FromResult(EditResult.Refused(NotAvailable));

    /// <summary>Builds sections from all project markers.</summary>
    public Func<Task<EditResult>> FromMarkers { get; init; } = () => Task.FromResult(EditResult.Refused(NotAvailable));

    /// <summary>Names clips after the sections they start in.</summary>
    public Func<Task<EditResult>> NameClips { get; init; } = () => Task.FromResult(EditResult.Refused(NotAvailable));

    /// <summary>Removes a section.</summary>
    public Func<SectionId, Task<EditResult>> Remove { get; init; } = _ => Task.FromResult(EditResult.Refused(NotAvailable));

    /// <summary>The actions of an editor; <paramref name="show"/> tells the user what a refusal said.</summary>
    public static SectionActions For(SectionEditor editor, Func<Task<EditResult>, Task<EditResult>> show)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(show);
        return new SectionActions
        {
            Add = start => show(editor.AddAsync(start)),
            Rename = (section, name) => show(editor.RenameAsync(section, name)),
            Span = editor.SpanAsync,
            Color = editor.ColorAsync,
            FromMarkers = editor.FromMarkersAsync,
            NameClips = editor.NameClipsAsync,
            Remove = section => show(editor.RemoveAsync(section)),
        };
    }
}
