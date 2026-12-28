using AudioLab.Core.Model;
using AudioLab.Core.Rules;

namespace AudioLab.Core.Commands;

/// <summary>Selection capture and placement share the ordinary range edit and validation paths.</summary>
internal static partial class RangeCommands
{
    private static CommandResult Copy(ProjectDocument document, CopyRange command, IIdService ids)
    {
        if (Check(document, command.Tracks, command.Start, command.End, out List<Track> tracks) is { } error)
        {
            return error;
        }
        List<RangeContents.Row> rows = [];
        foreach (Track track in tracks)
        {
            List<AudioClip> audio = [];
            List<MidiClip> midi = [];
            foreach (AudioClip clip in track.Clips.Where(c => RangeRules.Overlaps(c, command.Start, command.End)))
            {
                if (RangeRules.Portion(clip, command.Start, command.End) is not { } part)
                {
                    return CommandChecks.Rejected("The selected audio is too short to copy.");
                }
                audio.Add(part);
            }
            foreach (MidiClip clip in track.MidiClips)
            {
                if (clip.Start >= command.End - RangeRules.Tolerance || ClipRules.EndOf(clip) <= command.Start + RangeRules.Tolerance)
                {
                    continue;
                }
                if (MidiPortion(clip, command.Start, command.End) is not { } part)
                {
                    return CommandChecks.Rejected("Select at least 50 milliseconds of each MIDI clip.");
                }
                midi.Add(part);
            }
            rows.Add(new(track.Kind, [.. audio], [.. midi]));
        }
        if (rows.All(row => row.Audio.Count == 0 && row.Midi.Count == 0))
        {
            return CommandChecks.Rejected("Select a range containing clips.");
        }
        CommandResult result = command.Cut
            ? Delete(document, new DeleteRange
            {
                Project = command.Project,
                Tracks = command.Tracks,
                Start = command.Start,
                End = command.End,
            }, ids)
            : CommandResult.Ok(document);
        return result.Succeeded
            ? result with { Copied = new(document.Id, command.Start, command.End, [.. rows]) }
            : result;
    }

    private static MidiClip? MidiPortion(MidiClip clip, double start, double end)
    {
        double from = Math.Max(0, start - clip.Start);
        double until = Math.Min(clip.Length, end - clip.Start);
        if (from == 0 && until == clip.Length)
        {
            return clip;
        }
        if (until - from < MidiClip.MinLength - ProjectLimits.Tolerance)
        {
            return null;
        }
        List<MidiNote> notes = [];
        foreach (MidiNote note in clip.Notes)
        {
            double begin = Math.Max(note.Start, from);
            double length = Math.Min(note.Start + note.Duration, until) - begin;
            if (NoteRules.FitsNote(length))
            {
                notes.Add(note with { Start = begin - from, Duration = length });
            }
        }
        List<MidiControlChange> events = [.. clip.ControlChanges.Where(c => c.Time >= from && c.Time < until)
            .Select(c => c with { Time = c.Time - from })];
        MidiControlChange pedal = clip.ControlChanges.LastOrDefault(c => c.Controller == MidiRangeRules.SustainController && c.Time < from);
        if (pedal.Value >= MidiRangeRules.PedalDown && !events.Any(c => c.Time == 0 && c.Controller == pedal.Controller))
        {
            events.Insert(0, pedal with { Time = 0 });
        }
        return clip with
        {
            Start = Math.Max(start, clip.Start),
            Length = Math.Max(MidiClip.MinLength, until - from),
            Notes = [.. notes],
            ControlChanges = [.. events],
        };
    }

    private static CommandResult Paste(ProjectDocument document, PasteRange command, IIdService ids)
    {
        if (command.Contents is not { } source || source.Project != document.Id)
        {
            return CommandChecks.Rejected("Copy or cut a range in this project first.");
        }
        double duration = source.End - source.Start;
        if (Check(document, command.Tracks, command.Start, command.Start + duration, out List<Track> tracks) is { } error)
        {
            return error;
        }
        if (tracks.Count != source.Rows.Count || !tracks.Select(t => t.Kind).SequenceEqual(source.Rows.Select(row => row.Kind)))
        {
            return CommandChecks.Rejected("Select the same number and kinds of tracks as the copied range.");
        }
        bool shuffle = document.View.EditMode == EditMode.Shuffle;
        Dictionary<TrackId, Track> changes = [];
        for (int index = 0; index < tracks.Count; index++)
        {
            Track track = tracks[index];
            RangeContents.Row row = source.Rows[index];
            List<AudioClip> audio;
            List<MidiClip> midi;
            if (!shuffle)
            {
                audio = [.. track.Clips];
                midi = [.. track.MidiClips];
            }
            else if (!OpenGap(track, command.Start, duration, ids, out audio, out midi))
            {
                return CommandChecks.Rejected("Move the paste point away from the edge of the clip to split it.");
            }
            audio.AddRange(row.Audio.Select(c => c with { Id = ids.Next<ClipId>(), Start = command.Start + (c.Start - source.Start) }));
            midi.AddRange(row.Midi.Select(c => c with { Id = ids.Next<ClipId>(), Start = command.Start + (c.Start - source.Start) }));
            if (audio.Count > ProjectLimits.MaxClips || midi.Count > ProjectLimits.MaxClips)
            {
                return CommandChecks.OutOfRange($"A track has at most {ProjectLimits.MaxClips} clips of one kind.");
            }
            changes.Add(track.Id, track with { Clips = [.. audio], MidiClips = [.. midi] });
        }
        return CommandResult.Ok(document with { Tracks = [.. document.Tracks.Select(t => changes.GetValueOrDefault(t.Id, t))] });
    }

    private static bool OpenGap(
        Track track, double at, double duration, IIdService ids, out List<AudioClip> audio, out List<MidiClip> midi)
    {
        audio = [];
        midi = [];
        foreach (AudioClip clip in track.Clips)
        {
            double end = ClipRules.EndOf(clip);
            if (clip.Start >= at || end <= at)
            {
                audio.Add(clip.Start >= at ? clip with { Start = clip.Start + duration } : clip);
            }
            else if (RangeRules.Portion(clip, clip.Start, at) is { } left && RangeRules.Portion(clip, at, end) is { } right)
            {
                audio.Add(left with { Meta = clip.Meta });
                audio.Add(right with { Id = ids.Next<ClipId>(), Start = at + duration });
            }
            else
            {
                return false;
            }
        }
        foreach (MidiClip clip in track.MidiClips)
        {
            double end = ClipRules.EndOf(clip);
            if (clip.Start >= at || end <= at)
            {
                midi.Add(clip.Start >= at ? clip with { Start = clip.Start + duration } : clip);
            }
            else if (MidiPortion(clip, clip.Start, at) is { } left && MidiPortion(clip, at, end) is { } right)
            {
                midi.Add(left);
                midi.Add(right with { Id = ids.Next<ClipId>(), Start = at + duration });
            }
            else
            {
                return false;
            }
        }
        return true;
    }
}
