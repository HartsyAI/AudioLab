using AudioLab.Core.Commands;
using AudioLab.Core.Model;
using AudioLab.Core.Realtime;
using AudioLab.Core.Rules;

namespace AudioLab.Web.Services;

/// <summary>The edits of a track group, each one command sent by wire name; the server decides and its reasons come back as words.</summary>
public sealed class GroupEditor(LiveProject live)
{
    /// <summary>Folds a group to one row in the mixer, or shows its tracks.</summary>
    public Task<EditResult> SetCollapsedAsync(GroupId group, bool collapsed)
    {
        return RunAsync(project => live.SendAsync(new SetGroupCollapsed { Project = project, Group = group, Collapsed = collapsed }));
    }

    /// <summary>Sets the gain multiplier of a group, as one gesture: a drag is one undo step.</summary>
    public Task<EditResult> SetVolumeAsync(GroupId group, double volume)
    {
        return EditRunner.RunInGestureAsync(
            live,
            (project, gesture) => live.SendAsync(new SetGroupVolume { Project = project, Group = group, Volume = volume }, gesture));
    }

    /// <summary>Mutes or unmutes every member of a group.</summary>
    public Task<EditResult> SetMutedAsync(GroupId group, bool muted)
    {
        return RunAsync(project => live.SendAsync(new SetGroupMuted { Project = project, Group = group, Muted = muted }));
    }

    /// <summary>Solos or unsolos every member of a group.</summary>
    public Task<EditResult> SetSoloedAsync(GroupId group, bool soloed)
    {
        return RunAsync(project => live.SendAsync(new SetGroupSoloed { Project = project, Group = group, Soloed = soloed }));
    }

    /// <summary>Chooses whether the clips of a group draw in its colour.</summary>
    public Task<EditResult> SetTintAsync(GroupId group, bool tint)
    {
        return RunAsync(project => live.SendAsync(new SetGroupTint { Project = project, Group = group, Tint = tint }));
    }

    /// <summary>Recolours a group.</summary>
    public Task<EditResult> SetColorAsync(GroupId group, string color)
    {
        return RunAsync(project => live.SendAsync(new SetGroupColor { Project = project, Group = group, Color = color }));
    }

    /// <summary>Puts tracks in a new group, as one gesture; the group's id is in <see cref="EditResult.Created"/>.</summary>
    public Task<EditResult> CreateAsync(IReadOnlyList<TrackId> tracks)
    {
        return EditRunner.RunInGestureAsync(
            live,
            (project, gesture) => live.SendAsync(new CreateGroup { Project = project, Tracks = [.. tracks] }, gesture));
    }

    /// <summary>Moves tracks into a group, or out of their group when <paramref name="group"/> is null, as one gesture.</summary>
    public Task<EditResult> AssignAsync(IReadOnlyList<TrackId> tracks, GroupId? group)
    {
        return EditRunner.RunInGestureAsync(
            live,
            (project, gesture) => live.SendAsync(new AssignToGroup { Project = project, Tracks = [.. tracks], Group = group }, gesture));
    }

    /// <summary>Moves the group past its neighbour in one gesture.</summary>
    public Task<EditResult> MoveAsync(GroupId group, MoveDirection direction)
    {
        return EditRunner.RunInGestureAsync(
            live,
            (project, gesture) => live.SendAsync(new MoveGroup { Project = project, Group = group, Direction = direction }, gesture));
    }

    /// <summary>Renames a group, as one gesture.</summary>
    public Task<EditResult> RenameAsync(GroupId group, string name)
    {
        return EditRunner.RunInGestureAsync(
            live,
            (project, gesture) => live.SendAsync(new RenameGroup { Project = project, Group = group, Name = name }, gesture));
    }

    /// <summary>Takes every track out of a group and removes it, as one gesture.</summary>
    public Task<EditResult> UngroupAsync(GroupId group)
    {
        return EditRunner.RunInGestureAsync(live, (project, gesture) => live.SendAsync(new Ungroup { Project = project, Group = group }, gesture));
    }

    private Task<EditResult> RunAsync(Func<ProjectId, Task<CommandReply>> send) => EditRunner.RunAsync(live, send);
}
