using AudioLab.Core.Commands;
using AudioLab.Core.Model;
using AudioLab.Core.Rules;

namespace AudioLab.Web.Services;

/// <summary>The section edits of the session screen: each one command in its own gesture, so each is one undo step.</summary>
/// <param name="live">The open project.</param>
public sealed class SectionEditor(LiveProject live)
{
    /// <summary>Adds a section at a start, four bars long or cut short at the next; its id is in <see cref="EditResult.Created"/>.</summary>
    public Task<EditResult> AddAsync(double start)
    {
        return EditRunner.RunInGestureAsync(
            live,
            (project, gesture) => live.SendAsync(new AddSection { Project = project, Start = Math.Max(0, start) }, gesture));
    }

    /// <summary>Renames a section.</summary>
    public Task<EditResult> RenameAsync(SectionId section, string name)
    {
        return EditRunner.RunInGestureAsync(
            live,
            (project, gesture) => live.SendAsync(new RenameSection { Project = project, Section = section, Name = name }, gesture));
    }

    /// <summary>Sets one edge or moves the entire section to a time in seconds.</summary>
    public Task<EditResult> SpanAsync(SectionId section, SectionEdit edit, double time)
    {
        return EditRunner.RunInGestureAsync(live, (project, gesture) => live.SendAsync(new SetSectionSpan
        {
            Project = project,
            Section = section,
            Edit = edit,
            Start = edit == SectionEdit.End ? null : time,
            End = edit == SectionEdit.End ? time : null,
        }, gesture));
    }

    /// <summary>Sets one section's colour.</summary>
    public Task<EditResult> ColorAsync(SectionId section, string color)
    {
        return EditRunner.RunInGestureAsync(live, (project, gesture) =>
            live.SendAsync(new SetSectionColor { Project = project, Section = section, Color = color }, gesture));
    }

    /// <summary>Replaces the complete section list with sections derived from the markers.</summary>
    public Task<EditResult> FromMarkersAsync()
    {
        return EditRunner.RunInGestureAsync(live, (project, gesture) => live.SendAsync(new SectionsFromMarkers { Project = project }, gesture));
    }

    /// <summary>Names each clip after the section it starts in.</summary>
    public Task<EditResult> NameClipsAsync()
    {
        return EditRunner.RunInGestureAsync(live, (project, gesture) => live.SendAsync(new NameClipsAfterSections { Project = project }, gesture));
    }

    /// <summary>Removes a section.</summary>
    public Task<EditResult> RemoveAsync(SectionId section)
    {
        return EditRunner.RunInGestureAsync(
            live,
            (project, gesture) => live.SendAsync(new RemoveSection { Project = project, Section = section }, gesture));
    }
}
