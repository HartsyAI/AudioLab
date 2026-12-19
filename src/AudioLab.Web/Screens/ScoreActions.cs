using AudioLab.Core.Commands;
using AudioLab.Core.Model;
using AudioLab.Web.Services;

namespace AudioLab.Web.Screens;

/// <summary>One score command per save. Label changes leave the rest of a score on the server.</summary>
public sealed class ScoreActions
{
    /// <summary>Stores an audio clip's ABC notation and version label together.</summary>
    public Func<AudioClip, string, string, Task<EditResult>> Save { get; init; } =
        (_, _, _) => Task.FromResult(EditResult.Refused("The project is not connected."));

    /// <summary>Removes the score only, leaving the audio and its lyrics alone.</summary>
    public Func<ClipId, Task<EditResult>> Clear { get; init; } =
        _ => Task.FromResult(EditResult.Refused("The project is not connected."));

    /// <summary>The active session's commands.</summary>
    public static ScoreActions For(LiveProject live)
    {
        ArgumentNullException.ThrowIfNull(live);
        return new ScoreActions
        {
            Save = (clip, abc, label) => EditRunner.RunAsync(live, project =>
            {
                ScoreMeta? current = clip.Meta?.Score;
                if (current is not null && current.Abc == abc)
                {
                    return live.SendAsync(new SetScoreLabel { Project = project, Clip = clip.Id, Label = label });
                }
                return live.SendAsync(new SetClipScore
                {
                    Project = project,
                    Clip = clip.Id,
                    Abc = abc,
                    Label = label,
                    Truncated = current?.Truncated,
                    BudgetSeconds = current?.BudgetSeconds,
                    Style = current?.Style,
                    Lyrics = current?.Lyrics,
                    Cot = current?.Cot,
                    Seed = current?.Seed,
                    Model = current?.Model,
                    EngineId = current?.EngineId,
                    Parent = current?.Parent,
                    Source = current is null ? "manual" : current.Source,
                    Created = current?.Created,
                });
            }),
            Clear = clip => EditRunner.RunAsync(live, project => live.SendAsync(new ClearClipScore { Project = project, Clip = clip })),
        };
    }
}
