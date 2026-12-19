using AudioLab.Core.Model;
using AudioLab.Core.Rules;

namespace AudioLab.Web.Session;

/// <summary>The interval and contiguous track ids a range edit will affect, independent of the current zoom.</summary>
public sealed record ArrangementRange(double Start, double End, ValueList<TrackId> Tracks)
{
    /// <summary>Builds the selection in document order, including a drag from the bottom right back to the top left.</summary>
    public static ArrangementRange? Between(ProjectDocument document, int first, int last, double from, double to)
    {
        ArgumentNullException.ThrowIfNull(document);
        int top = Math.Min(first, last);
        int bottom = Math.Max(first, last);
        double start = Math.Min(from, to);
        double end = Math.Max(from, to);
        if (top < 0 || bottom >= document.Tracks.Count || start < 0 || end > ProjectLimits.MaxSeconds || !ClipRules.FitsPiece(end - start))
        {
            return null;
        }
        return new ArrangementRange(start, end, [.. document.Tracks.Skip(top).Take(bottom - top + 1).Select(track => track.Id)]);
    }

    /// <summary>The range split command only cuts audio. A boundary must fall inside a clip and leave two usable pieces.</summary>
    public bool CanSplitAudio(ProjectDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return FirstRow(document) is { } first && document.Tracks.Skip(first).Take(Tracks.Count)
            .Any(track => track.Clips.Any(clip => ClipRules.CanSplit(clip, Start) || ClipRules.CanSplit(clip, End)));
    }

    /// <summary>Returns the first row only while the same tracks remain together in the same order.</summary>
    public int? FirstRow(ProjectDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (Tracks.Count == 0)
        {
            return null;
        }
        for (int i = 0; i <= document.Tracks.Count - Tracks.Count; i++)
        {
            if (document.Tracks[i].Id == Tracks[0])
            {
                return document.Tracks.Skip(i).Take(Tracks.Count).Select(track => track.Id).SequenceEqual(Tracks) ? i : null;
            }
        }
        return null;
    }
}
