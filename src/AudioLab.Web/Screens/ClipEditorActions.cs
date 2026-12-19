using AudioLab.Core.Commands;
using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Web.Services;

namespace AudioLab.Web.Screens;

/// <summary>Each clip editor confirmation sends a single absolute edit through the live project.</summary>
public sealed class ClipEditorActions
{
    private static Task<EditResult> Unavailable() => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Renames either kind of clip.</summary>
    public Func<ClipId, string, Task<EditResult>> Rename { get; init; } = (_, _) => Unavailable();

    /// <summary>Sets the clip colour or clears the override to follow its track.</summary>
    public Func<ClipId, string?, Task<EditResult>> Color { get; init; } = (_, _) => Unavailable();

    /// <summary>Changes whether the clip plays.</summary>
    public Func<ClipId, bool, Task<EditResult>> Mute { get; init; } = (_, _) => Unavailable();

    /// <summary>Moves the take to the front or back of the track.</summary>
    public Func<ClipId, ClipLayer, Task<EditResult>> Layer { get; init; } = (_, _) => Unavailable();

    /// <summary>Places the clip at an exact second on its own track.</summary>
    public Func<ClipId, double, Task<EditResult>> Spot { get; init; } = (_, _) => Unavailable();

    /// <summary>Sets a MIDI clip's length.</summary>
    public Func<ClipId, double, Task<EditResult>> Length { get; init; } = (_, _) => Unavailable();

    /// <summary>Moves one audio edge to an absolute timeline time.</summary>
    public Func<ClipId, ClipEdge, double, Task<EditResult>> Trim { get; init; } = (_, _, _) => Unavailable();

    /// <summary>Sets the duration of one fade without writing the opposite fade.</summary>
    public Func<ClipId, ClipEdge, double, Task<EditResult>> Fade { get; init; } = (_, _, _) => Unavailable();

    /// <summary>Sets linear gain before the track effects.</summary>
    public Func<ClipId, double, Task<EditResult>> Gain { get; init; } = (_, _) => Unavailable();

    /// <summary>Uses the same senders as the arrangement and piano roll for shared operations.</summary>
    public static ClipEditorActions For(LiveProject live, SessionEditor editor, MidiEditor midi)
    {
        ArgumentNullException.ThrowIfNull(live);
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(midi);
        return new ClipEditorActions
        {
            Spot = (clip, start) => editor.MoveClipAsync(clip, start, null),
            Length = midi.SetLengthAsync,
            Rename = (clip, name) => EditRunner.RunAsync(live, project =>
                live.SendAsync(new RenameClip { Project = project, Clip = clip, Name = name })),
            Color = (clip, color) => EditRunner.RunAsync(live, project =>
                live.SendAsync(new SetClipColor { Project = project, Clip = clip, Color = color })),
            Mute = (clip, muted) => EditRunner.RunAsync(live, project =>
                live.SendAsync(new SetClipMuted { Project = project, Clip = clip, Muted = muted })),
            Layer = (clip, layer) => EditRunner.RunAsync(live, project =>
                live.SendAsync(new ReorderClip { Project = project, Clip = clip, Layer = layer })),
            Trim = (clip, edge, time) => EditRunner.RunAsync(live, project =>
                live.SendAsync(new TrimClip { Project = project, Clip = clip, Edge = edge, Time = time })),
            Gain = (clip, gain) => EditRunner.RunAsync(live, project =>
                live.SendAsync(new SetClipGain { Project = project, Clip = clip, Gain = gain })),
            Fade = (clip, edge, duration) => EditRunner.RunAsync(live, project =>
                live.SendAsync(new SetClipFades
                {
                    Project = project,
                    Clip = clip,
                    FadeIn = edge == ClipEdge.Start ? duration : null,
                    FadeOut = edge == ClipEdge.End ? duration : null,
                })),
        };
    }
}
