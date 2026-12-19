using AudioLab.Core.Model;
using AudioLab.Core.Rules;

namespace AudioLab.Web.Session;

/// <summary>Previews a selected clip's edge without changing the document. Release sends only the changed edge.</summary>
internal sealed class ClipEdgeDrag(AudioClip original, ClipEdge edge, bool fade, double x, TimelineGeometry scale, GridSnap grid)
{
    /// <summary>The preview uses the same bounds as the server, including the opposite fade.</summary>
    public AudioClip Preview(double laneX)
    {
        double delta = laneX - x;
        if (Math.Abs(delta) < ClipDrag.Threshold)
        {
            return original;
        }
        double seconds = scale.Seconds(delta);
        if (fade)
        {
            return edge == ClipEdge.Start
                ? ClipRules.SetFades(original, original.FadeIn + seconds, null)
                : ClipRules.SetFades(original, null, original.FadeOut - seconds);
        }
        return edge == ClipEdge.Start
            ? ClipRules.TrimStart(original, grid.Place(original.Start + seconds))
            : ClipRules.TrimEnd(original, grid.Place(ClipRules.EndOf(original) + seconds));
    }

    /// <summary>Returns the duration or timeline position to send, or null after a click or a return to the original edge.</summary>
    public (ClipEdge Edge, bool Fade, double Value)? Commit(double laneX)
    {
        double final = Value(Preview(laneX));
        return Math.Abs(final - Value(original)) < TimelineRules.NoMove ? null : (edge, fade, final);
    }

    private double Value(AudioClip clip) => fade
        ? edge == ClipEdge.Start ? clip.FadeIn : clip.FadeOut
        : edge == ClipEdge.Start ? clip.Start : ClipRules.EndOf(clip);
}
