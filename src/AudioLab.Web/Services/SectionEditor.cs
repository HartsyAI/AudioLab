using AudioLab.Core.Commands;
using AudioLab.Core.Model;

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

    /// <summary>Removes a section.</summary>
    public Task<EditResult> RemoveAsync(SectionId section)
    {
        return EditRunner.RunInGestureAsync(
            live,
            (project, gesture) => live.SendAsync(new RemoveSection { Project = project, Section = section }, gesture));
    }
}
