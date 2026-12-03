using AudioLab.Core.Model;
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
            Remove = section => show(editor.RemoveAsync(section)),
        };
    }
}
