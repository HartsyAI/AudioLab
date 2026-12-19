using System.Globalization;
using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Web.Components;

namespace AudioLab.Web.Session;

/// <summary>An audio take in a selection. The menu lists the front layer of each track first.</summary>
public sealed record TakeChoice(TrackId Track, ClipId Clip, MenuItem Item)
{
    /// <summary>Include the layer number so takes with the same name remain distinguishable.</summary>
    public static IReadOnlyList<TakeChoice> InRange(ProjectDocument document, ArrangementRange range)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(range);
        List<TakeChoice> choices = [];
        if (range.FirstRow(document) is not { } first)
        {
            return choices;
        }
        for (int row = first; row < first + range.Tracks.Count; row++)
        {
            Track track = document.Tracks[row];
            for (int i = track.Clips.Count - 1; i >= 0; i--)
            {
                AudioClip clip = track.Clips[i];
                double start = Math.Max(range.Start, clip.Start);
                double end = Math.Min(range.End, ClipRules.EndOf(clip));
                if (!ClipRules.FitsPiece(end - start))
                {
                    continue;
                }
                string label = string.Create(CultureInfo.InvariantCulture,
                    $"Track {row + 1} · Take {i + 1} · {clip.Name} ({start:0.###}–{end:0.###} s)");
                if (clip.Muted)
                {
                    label += " · muted";
                }
                choices.Add(new TakeChoice(track.Id, clip.Id, new MenuItem(clip.Id.Value, label, string.Empty, Disabled: clip.Muted)));
            }
        }
        return choices;
    }
}
