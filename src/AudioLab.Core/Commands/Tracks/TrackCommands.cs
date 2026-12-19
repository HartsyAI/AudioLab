using AudioLab.Core.Model;
using AudioLab.Core.Rules;

namespace AudioLab.Core.Commands;

/// <summary>The track commands: add, remove, rename, recolour and reorder. A track kind is chosen when it is added.</summary>
internal static class TrackCommands
{
    public static void Register(CommandRegistryBuilder builder, TrackCommandJsonContext json)
    {
        builder
            .Add("track_add", "Adds an empty track at the bottom and allocates its id.", json.AddTrack, Add)
            .Add("track_duplicate",
                "Copies a track below it, sharing media. Returns ids in order: track, audio clips, MIDI clips, effects in chain order.",
                json.DuplicateTrack, Duplicate)
            .Add("track_remove", "Removes a track, the sends into it if it is a bus, a group it leaves empty, and the score-parent and stem links other clips had to its clips.", json.RemoveTrack, Remove)
            .Add("track_rename", "Renames a track.", json.RenameTrack, Rename)
            .Add("track_set_color", "Recolours a track; its clips that have no colour of their own follow it.", json.SetTrackColor, SetColor)
            .Add("track_move", "Moves a track one step or to a target row, keeping groups together.", json.MoveTrack, Move);
    }

    private static CommandResult Add(ProjectDocument document, AddTrack command, IIdService ids)
    {
        TrackKind kind = command.Kind ?? TrackKind.Audio;
        if (document.Tracks.Count >= ProjectLimits.MaxTracks)
        {
            return CommandChecks.OutOfRange($"A project has at most {ProjectLimits.MaxTracks} tracks.");
        }
        if (CommandChecks.TooLong(command.Name) is { } tooLong)
        {
            return tooLong;
        }
        if (command.Preset is not null && kind != TrackKind.Instrument)
        {
            return CommandChecks.Rejected("A preset belongs to an instrument track.");
        }
        string preset = command.Preset ?? InstrumentPresets.DefaultSynth;
        if (kind == TrackKind.Instrument && !InstrumentPresets.Names.Contains(preset))
        {
            return CommandChecks.OutOfRange($"The preset must be one of: {string.Join(", ", InstrumentPresets.Names)}.");
        }
        Instrument? instrument = kind != TrackKind.Instrument
            ? null
            : preset == InstrumentPresets.Sampler ? InstrumentPresets.CreateSampler() : InstrumentPresets.CreateSynth(preset);
        string prefix = kind switch
        {
            TrackKind.Bus => "Bus",
            TrackKind.Instrument => preset,
            _ => "Track",
        };
        string name = string.IsNullOrWhiteSpace(command.Name) ? GroupRules.NextTrackName(document.Tracks, prefix) : command.Name.Trim();
        string color = command.Color ?? ProjectDefaults.TrackColor(document.Tracks.Count);
        Track added = ProjectDefaults.NewTrack(ids.Next<TrackId>(), name, kind, color, instrument);
        return CommandResult.Ok(document with { Tracks = [.. document.Tracks, added] }, added.Id.Value);
    }

    private static CommandResult Duplicate(ProjectDocument document, DuplicateTrack command, IIdService ids)
    {
        List<Track> tracks = [.. document.Tracks];
        int index = tracks.FindIndex(candidate => candidate.Id == command.Track);
        if (index < 0)
        {
            return CommandChecks.NotFound("track", command.Track.Value);
        }
        if (tracks.Count >= ProjectLimits.MaxTracks)
        {
            return CommandChecks.OutOfRange($"A project has at most {ProjectLimits.MaxTracks} tracks.");
        }
        Track source = tracks[index];
        // Note ids are local to a MIDI clip. The track, clips and inserts each need their own project ids.
        Track copy = source with
        {
            Id = ids.Next<TrackId>(),
            Name = ClipRules.NextCopyName(source.Name),
            Armed = false,
            Monitor = false,
            Soloed = false,
            TakeCount = 0,
            Clips = [.. source.Clips.Select(clip => clip with { Id = ids.Next<ClipId>(), Meta = ClipRules.LyricsOnly(clip.Meta) })],
            MidiClips = [.. source.MidiClips.Select(clip => clip with { Id = ids.Next<ClipId>() })],
            Effects = [.. source.Effects.Select(effect => effect with { Id = ids.Next<EffectId>() })],
        };
        tracks.Insert(index + 1, copy);
        GroupedTracks grouped = GroupRules.Normalize(tracks, document.Groups);
        ValueList<string> created =
        [
            copy.Id.Value,
            .. copy.Clips.Select(clip => clip.Id.Value),
            .. copy.MidiClips.Select(clip => clip.Id.Value),
            .. copy.Effects.Select(effect => effect.Id.Value),
        ];
        return CommandResult.Ok(document with { Tracks = [.. grouped.Tracks], Groups = [.. grouped.Groups] }, created);
    }

    private static CommandResult Remove(ProjectDocument document, RemoveTrack command, IIdService ids)
    {
        Track? removed = document.Tracks.FirstOrDefault(track => track.Id == command.Track);
        if (removed is null)
        {
            return CommandChecks.NotFound("track", command.Track.Value);
        }
        IEnumerable<Track> remaining = document.Tracks
            .Where(track => track.Id != command.Track)
            .Select(track => removed.Kind == TrackKind.Bus ? track with { Sends = [.. track.Sends.Where(send => send.Bus != removed.Id)] } : track);
        GroupedTracks grouped = GroupRules.Normalize(ClipLinks.ClearDangling(remaining), document.Groups);
        return CommandResult.Ok(document with { Tracks = [.. grouped.Tracks], Groups = [.. grouped.Groups] });
    }

    private static CommandResult Rename(ProjectDocument document, RenameTrack command, IIdService ids)
    {
        return CommandChecks.Named(command.Name)
            ?? TrackEdits.Replace(document, command.Track, track => track with { Name = command.Name.Trim() });
    }

    private static CommandResult SetColor(ProjectDocument document, SetTrackColor command, IIdService ids)
    {
        return TrackEdits.Replace(document, command.Track, track => track with { Color = command.Color });
    }

    private static CommandResult Move(ProjectDocument document, MoveTrack command, IIdService ids)
    {
        if (!document.Tracks.Any(track => track.Id == command.Track))
        {
            return CommandChecks.NotFound("track", command.Track.Value);
        }
        if (command.Target is { } target)
        {
            List<Track> tracks = [.. document.Tracks];
            int from = tracks.FindIndex(track => track.Id == command.Track);
            int over = tracks.FindIndex(track => track.Id == target);
            if (over < 0)
            {
                return CommandChecks.NotFound("track", target.Value);
            }
            if (from == over)
            {
                return CommandResult.Ok(document);
            }
            if (GroupRules.DropRow(tracks, from, over) is not { } to)
            {
                return CommandChecks.Rejected("Move a grouped track within its group.");
            }
            if ((command.Direction == MoveDirection.Up) != (from > to))
            {
                return CommandChecks.Rejected("The track order has changed. Choose the destination again.");
            }
            Track item = tracks[from];
            tracks.RemoveAt(from);
            tracks.Insert(to, item);
            return CommandResult.Ok(document with { Tracks = [.. tracks] });
        }
        IReadOnlyList<Track>? moved = GroupRules.MoveTrack(document.Tracks, command.Track, command.Direction);
        return CommandResult.Ok(moved is null ? document : document with { Tracks = [.. moved] });
    }
}
