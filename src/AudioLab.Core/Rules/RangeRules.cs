using AudioLab.Core.Model;

namespace AudioLab.Core.Rules;

/// <summary>The range rules of the old DAW: what a range delete and a range split do to the clips of a track. Times are seconds.</summary>
/// <remarks>
/// Two tolerances apply and mean different things. <see cref="Tolerance"/> (a millionth of a second) decides whether a clip touches the range
/// at all: one that overlaps it by less is left alone. <see cref="ProjectLimits.Tolerance"/> (a billionth) is only the slack of a subtraction when a
/// length is compared with <see cref="MinLength"/>, in <see cref="ClipRules.FitsPiece"/>, so that exactly 4 to 4.001 is a millisecond. The
/// minimum is the same for a range, a piece a delete leaves and a piece a split leaves. A piece may be shorter than the
/// <see cref="ClipRules.MinClipLength"/> a trim leaves; a later trim of it then makes it at least that long where the file allows.
/// </remarks>
public static class RangeRules
{
    /// <summary>The shortest range, and the shortest piece of a clip a range delete or split leaves.</summary>
    public const double MinLength = ClipRules.SplitMargin;

    /// <summary>Clips that touch a range only within this many seconds are not cut by it.</summary>
    public const double Tolerance = 1e-6;

    /// <summary>Whether a clip has audio inside the range, which is how the old DAW told a clip a delete cuts from one it leaves alone.</summary>
    public static bool Overlaps(AudioClip clip, double start, double end)
    {
        ArgumentNullException.ThrowIfNull(clip);
        return !(ClipRules.EndOf(clip) <= start + Tolerance || clip.Start >= end - Tolerance);
    }

    /// <summary>The clips of a track with the range removed.</summary>
    /// <remarks>
    /// A clip across an edge is cut back to the part outside, a clip across the whole range is cut into two, and a clip inside is gone.
    /// With <paramref name="ripple"/> every clip that starts at or after the end moves earlier by the length of the range, which closes
    /// the gap. A piece shorter than <see cref="MinLength"/> is dropped. A clip that keeps one piece keeps its id and everything else; one that
    /// keeps two gives the left piece its id and metadata and the right piece a new id and only the lyrics, as a split does.
    /// </remarks>
    public static ValueList<AudioClip> Delete(IReadOnlyList<AudioClip> clips, double start, double end, bool ripple, Func<ClipId> newId)
    {
        ArgumentNullException.ThrowIfNull(clips);
        ArgumentNullException.ThrowIfNull(newId);
        double length = end - start;
        List<AudioClip> kept = [];
        foreach (AudioClip clip in clips)
        {
            if (!Overlaps(clip, start, end))
            {
                kept.Add(clip);
                continue;
            }
            double clipEnd = ClipRules.EndOf(clip);
            bool left = ClipRules.FitsPiece(start - clip.Start);
            bool right = ClipRules.FitsPiece(clipEnd - end);
            if (left)
            {
                kept.Add(LeftPiece(clip, start));
            }
            if (right)
            {
                AudioClip piece = RightPiece(clip, end);
                kept.Add(left ? piece with { Id = newId(), Meta = ClipRules.LyricsOnly(clip.Meta) } : piece);
            }
        }
        AudioClip Close(AudioClip clip) => clip.Start >= end - Tolerance ? clip with { Start = Math.Max(0, clip.Start - length) } : clip;
        return [.. ripple ? kept.Select(Close) : kept];
    }

    /// <summary>The MIDI clips of a track with the range removed from each, as <see cref="MidiRangeRules.TryDelete"/> does for one.</summary>
    /// <returns>False, with the id of the first clip that cannot take the cut in <paramref name="refused"/>, when one would pass a limit.</returns>
    public static bool TryDelete(
        IReadOnlyList<MidiClip> clips,
        double start,
        double end,
        bool ripple,
        out ValueList<MidiClip> result,
        out ClipId? refused)
    {
        ArgumentNullException.ThrowIfNull(clips);
        List<MidiClip> kept = [];
        result = [];
        refused = null;
        foreach (MidiClip clip in clips)
        {
            if (!MidiRangeRules.TryDelete(clip, start, end, ripple, out MidiClip? cut))
            {
                refused = clip.Id;
                return false;
            }
            if (cut is not null)
            {
                kept.Add(cut);
            }
        }
        result = [.. kept];
        return true;
    }

    /// <summary>The clips of a track cut at both edges of the range, each cut a split: the left piece keeps the id, the right one is new.</summary>
    public static ValueList<AudioClip> Split(IReadOnlyList<AudioClip> clips, double start, double end, Func<ClipId> newId)
    {
        ArgumentNullException.ThrowIfNull(clips);
        ArgumentNullException.ThrowIfNull(newId);
        List<AudioClip> result = [];
        foreach (AudioClip clip in clips)
        {
            List<AudioClip> pieces = [clip];
            foreach (double at in new[] { start, end })
            {
                List<AudioClip> next = [];
                foreach (AudioClip piece in pieces)
                {
                    if (ClipRules.CanSplit(piece, at))
                    {
                        (AudioClip a, AudioClip b) = ClipRules.Split(piece, at, newId());
                        next.AddRange([a, b]);
                    }
                    else
                    {
                        next.Add(piece);
                    }
                }
                pieces = next;
            }
            result.AddRange(pieces);
        }
        return [.. result];
    }

    /// <summary>The name a clip takes from the section it starts in: the section's name, a dash, the track's name; cut to the name limit.</summary>
    public static string ClipName(Section section, string trackName)
    {
        ArgumentNullException.ThrowIfNull(section);
        ArgumentNullException.ThrowIfNull(trackName);
        string tail = $" - {trackName}";
        if (section.Name.Length + tail.Length <= ProjectLimits.MaxName)
        {
            return section.Name + tail;
        }
        // The section's part is cut first, so the track's name stays whole and no dash is left dangling.
        if (Cut(section.Name, ProjectLimits.MaxName - tail.Length) is { Length: > 0 } head)
        {
            return head + tail;
        }
        // The track's name alone fills the limit: cut the whole, and drop a dash the cut leaves at the end.
        string whole = Cut(section.Name + tail, ProjectLimits.MaxName);
        string trimmed = whole.TrimEnd('-', ' ');
        return trimmed.Length > 0 ? trimmed : whole;
    }

    // At most room characters, never cutting a surrogate pair in half (a lone half is not text a project keeps), without trailing blanks.
    private static string Cut(string text, int room)
    {
        if (room <= 0)
        {
            return string.Empty;
        }
        if (text.Length <= room)
        {
            return text;
        }
        return text[..(char.IsHighSurrogate(text[room - 1]) ? room - 1 : room)].TrimEnd();
    }

    // Whether a MIDI clip lies wholly inside the range, an edge counting when it is within the tolerance of it.
    internal static bool Inside(MidiClip clip, double start, double end)
    {
        return clip.Start >= start - Tolerance && ClipRules.EndOf(clip) <= end + Tolerance;
    }

    /// <summary>Copies just the selected audio. The caller assigns the new id. Only lyrics follow a copy.</summary>
    public static AudioClip? Portion(AudioClip clip, double start, double end)
    {
        ArgumentNullException.ThrowIfNull(clip);
        double from = Math.Max(start, clip.Start);
        double until = Math.Min(end, ClipRules.EndOf(clip));
        if (!ClipRules.FitsPiece(until - from))
        {
            return null;
        }
        AudioClip part = from > clip.Start ? RightPiece(clip, from) : clip;
        if (until < ClipRules.EndOf(clip))
        {
            part = LeftPiece(part, until);
        }
        return part with { Meta = ClipRules.LyricsOnly(clip.Meta) };
    }

    private static AudioClip LeftPiece(AudioClip clip, double start)
    {
        double length = start - clip.Start;
        return clip with
        {
            TrimEnd = clip.Duration - clip.Offset - length,
            FadeIn = Math.Min(clip.FadeIn, length),
            FadeOut = 0,
        };
    }

    private static AudioClip RightPiece(AudioClip clip, double end)
    {
        double cut = end - clip.Start;
        double length = ClipRules.EndOf(clip) - end;
        return clip with
        {
            Start = end,
            Offset = clip.Offset + cut,
            FadeIn = 0,
            FadeOut = Math.Min(clip.FadeOut, length),
        };
    }
}
