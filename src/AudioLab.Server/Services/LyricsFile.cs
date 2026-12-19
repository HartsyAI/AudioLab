using System.Globalization;
using System.Text;
using AudioLab.Core.Model;
using AudioLab.Core.Rules;

namespace AudioLab.Server.Services;

/// <summary>Writes the selected clip's timed lines, including a muted original whose vocal stem is playing.</summary>
internal static class LyricsFile
{
    internal static byte[] Write(AudioClip clip, bool subtitles)
    {
        StringBuilder text = new();
        int number = 0;
        foreach (IGrouping<int?, LyricWord> line in LyricsRules.Placed(clip).OrderBy(word => word.Start)
            .ThenBy(word => word.End).GroupBy(word => word.Line))
        {
            if (number > 0)
            {
                text.Append(subtitles ? "\n\n" : "\n");
            }
            number++;
            double start = line.First().Start;
            if (subtitles)
            {
                long from = Round(start, 1000);
                long until = Math.Max(from + 1, Round(line.Max(word => word.End), 1000));
                text.Append(CultureInfo.InvariantCulture, $"{number}\n{Cue(from)} --> {Cue(until)}\n");
                text.AppendJoin(' ', line.Select(word => word.Word));
            }
            else
            {
                text.Append('[').Append(Stamp(start)).Append(']');
                text.AppendJoin(' ', line.Select(word => $"<{Stamp(word.Start)}>{word.Word}"));
            }
        }
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    // Round the total first, so the carry at 59.999 seconds advances the minute.
    private static long Round(double seconds, int scale) => (long)Math.Floor(seconds * scale + 0.5);

    private static string Stamp(double seconds)
    {
        long ticks = Round(seconds, 100);
        return FormattableString.Invariant($"{ticks / 6000:00}:{ticks / 100 % 60:00}.{ticks % 100:00}");
    }

    private static string Cue(long ticks) =>
        FormattableString.Invariant($"{ticks / 3600000:00}:{ticks / 60000 % 60:00}:{ticks / 1000 % 60:00},{ticks % 1000:000}");
}
