using AudioLab.Core.Model;

namespace AudioLab.Core.Rules;

/// <summary>Extends two facing audio edges into a selection up to the media bounds, keeping their outer ends fixed.</summary>
public static class CrossfadeRules
{
    private const double MinimumOverlap = 0.005;

    /// <summary>Finds the outer pair, preferring the latest left end and earliest right start. Ties retain track order.</summary>
    public static (AudioClip Left, AudioClip Right, bool Separate)? Pair(Track track, double start, double end)
    {
        ArgumentNullException.ThrowIfNull(track);
        AudioClip? left = null;
        AudioClip? right = null;
        foreach (AudioClip clip in track.Clips)
        {
            if (clip.Muted)
            {
                continue;
            }
            double until = ClipRules.EndOf(clip);
            if (clip.Start < start && until > start - TimelineRules.SameSpot && until <= end + TimelineRules.SameSpot &&
                (left is null || until > ClipRules.EndOf(left)))
            {
                left = clip;
            }
            if (clip.Start >= start - TimelineRules.SameSpot && clip.Start < end && until > end &&
                (right is null || clip.Start < right.Start))
            {
                right = clip;
            }
        }
        if (left is null || right is null || left.Id == right.Id)
        {
            return null;
        }

        double extendLeft = Math.Clamp(end - ClipRules.EndOf(left), 0, left.TrimEnd);
        double extendRight = Math.Max(0, Math.Min(right.Start - start, right.Offset));
        left = left with { TrimEnd = left.TrimEnd - extendLeft };
        right = right with { Start = right.Start - extendRight, Offset = right.Offset - extendRight };
        double overlap = ClipRules.EndOf(left) - right.Start;
        bool separate = overlap < MinimumOverlap;
        double fade = separate ? Math.Max(MinimumOverlap, (end - start) / 2) : overlap;
        double leftIn = Math.Min(left.FadeIn, Math.Max(0, ClipRules.VisibleLength(left) - fade));
        double rightOut = Math.Min(right.FadeOut, Math.Max(0, ClipRules.VisibleLength(right) - fade));
        return (ClipRules.SetFades(left, leftIn, fade), ClipRules.SetFades(right, fade, rightOut), separate);
    }

    /// <summary>Updates the two clips in place in the layer order, preserving their ids, links and metadata.</summary>
    internal static Track Apply(Track track, double start, double end)
    {
        if (Pair(track, start, end) is not { } pair)
        {
            return track;
        }
        return track with
        {
            Clips = [.. track.Clips.Select(clip => clip.Id == pair.Left.Id ? pair.Left : clip.Id == pair.Right.Id ? pair.Right : clip)],
        };
    }
}
