using AudioLab.Core.Model;
using AudioLab.Core.Rules;

namespace AudioLab.Web.Session;

/// <summary>Placed lines for the arrangement. Built per edit, never by a playback tick.</summary>
public sealed class LyricTimeline
{
    private const double Hold = 1.5;

    private readonly Cue[] _cues;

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
        _cues = [.. Cues(lines.OrderBy(line => line.Words[0].Start).ThenBy(line => line.Words[0].End))];
    }

    internal bool HasLines => _cues.Length > 0;

    // Index returns to interrupted lines as well as starts. Each line enters and leaves the stack once per edit.
    private static IEnumerable<Cue> Cues(IEnumerable<Line> lines)
    {
        Stack<Line> active = new();
        foreach (Line line in lines)
        {
            double start = line.Words[0].Start;
            while (active.TryPeek(out Line? top) && top.End <= start)
            {
                active.Pop();
                if (top.End < start && active.TryPeek(out Line? resumed))
                {
                    yield return new Cue(top.End, resumed);
                }
            }
            // An earlier line ending under this one cannot return.
            while (active.TryPeek(out Line? covered) && covered.End <= line.End)
            {
                active.Pop();
            }
            active.Push(line);
            yield return new Cue(start, line);
        }
        while (active.TryPop(out Line? last) && active.TryPeek(out Line? resumed))
        {
            yield return new Cue(last.End, resumed);
        }
    }

    // The latest line holds briefly after its end. During a longer gap preview only the next line.
    internal (Line? Current, Cue? Next) At(double time)
    {
        int next = 0;
        int high = _cues.Length;
        while (next < high)
        {
            int middle = (next + high) / 2;
            if (_cues[middle].Start <= time)
            {
                next = middle + 1;
            }
            else
            {
                high = middle;
            }
        }
        Line? current = next > 0 && time <= _cues[next - 1].Line.End + Hold ? _cues[next - 1].Line : null;
        return (current, next < _cues.Length ? _cues[next] : null);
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

    internal sealed record Cue(double Start, Line Line)
    {
        internal string SeekName => $"Seek to {Line.Preview} at {TimeText.Counter(Start)}";
    }

    internal sealed record Line(LyricWord[] Words, double End)
    {
        internal string Preview { get; } = string.Join(' ', Words.Take(LyricsRules.LineWords).Select(word => word.Word))
            + (Words.Length > LyricsRules.LineWords ? " …" : string.Empty);
    }
}
