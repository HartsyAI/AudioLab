using AudioLab.Core.Model;
using AudioLab.Core.Rules;

namespace AudioLab.Web.Session;

/// <summary>Placed lines for the arrangement. Built per edit, never by a playback tick.</summary>
public sealed class LyricTimeline
{
    private const double Hold = 1.5;

    private readonly Line[] _lines;

    internal LyricTimeline(ProjectDocument document)
    {
        List<Line> lines = [];
        foreach (Track track in document.Tracks)
        {
            if (!track.Clips.Any(clip => !clip.Muted && LyricsRules.IsTimed(clip.Meta?.Lyrics))
                || MixRules.SilenceOf(document, track) != MixSilence.None)
            {
                continue;
            }
            ILookup<ClipId, AudibleSpan> audible = LayerRules.AudibleSpans(track.Clips).ToLookup(span => span.Clip);
            foreach (AudioClip clip in track.Clips)
            {
                if (clip.Muted || clip.Meta?.Lyrics is null)
                {
                    continue;
                }
                AudibleSpan[] spans = [.. audible[clip.Id].OrderBy(span => span.Start)];
                IEnumerable<LyricWord> words = LyricsRules.Placed(clip)
                    .Where(word => Heard(spans, (word.Start + word.End) / 2))
                    .OrderBy(word => word.Start).ThenBy(word => word.End);
                foreach (IGrouping<int?, LyricWord> line in words.GroupBy(word => word.Line))
                {
                    lines.Add(new Line([.. line], line.Max(word => word.End)));
                }
            }
        }
        _lines = [.. lines.OrderBy(line => line.Words[0].Start).ThenBy(line => line.Words[0].End)];
    }

    internal bool HasLines => _lines.Length > 0;

    // The latest line holds briefly after its end. During a longer gap preview only the next line.
    internal (Line? Current, Line? Next) At(double time)
    {
        int next = 0;
        int high = _lines.Length;
        while (next < high)
        {
            int middle = (next + high) / 2;
            if (_lines[middle].Words[0].Start <= time)
            {
                next = middle + 1;
            }
            else
            {
                high = middle;
            }
        }
        Line? current = next > 0 && time <= _lines[next - 1].End + Hold ? _lines[next - 1] : null;
        return (current, next < _lines.Length ? _lines[next] : null);
    }

    private static bool Heard(AudibleSpan[] spans, double middle)
    {
        int low = 0;
        int high = spans.Length;
        while (low < high)
        {
            int i = (low + high) / 2;
            if (spans[i].End < middle - 1e-6)
            {
                low = i + 1;
            }
            else
            {
                high = i;
            }
        }
        return low < spans.Length && spans[low].Start <= middle + 1e-6;
    }

    internal sealed record Line(LyricWord[] Words, double End)
    {
        internal string Preview { get; } = string.Join(' ', Words.Take(LyricsRules.LineWords).Select(word => word.Word))
            + (Words.Length > LyricsRules.LineWords ? " …" : string.Empty);
    }
}
