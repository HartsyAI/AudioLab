using AudioLab.Core.Commands;
using AudioLab.Core.Model;
using AudioLab.Core.Realtime;
using AudioLab.Core.Rules;
using AudioLab.Web.Media;
using AudioLab.Web.Session;

namespace AudioLab.Web.Services;

/// <summary>The edits the session screen makes, each one command sent by wire name; the server decides and its reasons come back as words.</summary>
public sealed class SessionEditor(LiveProject live)
{
    /// <summary>Adds an empty track at the bottom; the new track's id is in <see cref="EditResult.Created"/>.</summary>
    public Task<EditResult> AddTrackAsync(TrackKind kind = TrackKind.Audio)
    {
        return RunAsync(project => live.SendAsync(new AddTrack { Project = project, Kind = kind }));
    }

    /// <summary>Links the stored outputs to the exact source interval that was sent to the model.</summary>
    public Task<EditResult> AddStemsAsync(AudioClip clip, StemFiles files)
    {
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentNullException.ThrowIfNull(files);
        return RunAsync(project => live.SendAsync(new AddStemTracks
        {
            Project = project,
            Clip = clip.Id,
            Original = clip.Media,
            Offset = clip.Offset,
            Length = ClipRules.VisibleLength(clip),
            Outputs = [.. files.Files.Select(file => new StemOutput(file.Key, MediaId.From(file.Value.Id)))],
        }));
    }

    /// <summary>Places the rendered file on a new track in a single undo step.</summary>
    public Task<EditResult> AddAudioTrackAsync(MediaSummary file, double start, TrackId? instrument = null)
    {
        ArgumentNullException.ThrowIfNull(file);
        return RunAsync(project => live.SendAsync(new AddAudioTrack
        {
            Project = project,
            Instrument = instrument,
            Name = Path.GetFileNameWithoutExtension(file.Name),
            Media = MediaId.From(file.Id),
            Start = start,
            Duration = file.Duration,
        }));
    }

    /// <summary>Duplicates the track and returns its id followed by the copied clip and effect ids.</summary>
    public Task<EditResult> DuplicateTrackAsync(TrackId track)
    {
        return RunAsync(project => live.SendAsync(new DuplicateTrack { Project = project, Track = track }));
    }

    /// <summary>Moves one track by one step, respecting group boundaries.</summary>
    public Task<EditResult> MoveTrackAsync(TrackId track, MoveDirection direction) => MoveTrackAsync(track, direction, null);

    /// <summary>Moves one track to a target row or by one step when the target is absent.</summary>
    public Task<EditResult> MoveTrackAsync(TrackId track, MoveDirection direction, TrackId? target)
    {
        return RunAsync(project => live.SendAsync(new MoveTrack { Project = project, Track = track, Direction = direction, Target = target }));
    }

    /// <summary>Removes the named track and lets the server clean up its references.</summary>
    public Task<EditResult> RemoveTrackAsync(TrackId track)
    {
        return RunAsync(project => live.SendAsync(new RemoveTrack { Project = project, Track = track }));
    }

    /// <summary>Renames a track.</summary>
    public Task<EditResult> RenameTrackAsync(TrackId track, string name)
    {
        return RunAsync(project => live.SendAsync(new RenameTrack { Project = project, Track = track, Name = name }));
    }

    /// <summary>Mutes or unmutes a track.</summary>
    public Task<EditResult> SetMutedAsync(TrackId track, bool muted)
    {
        return RunAsync(project => live.SendAsync(new SetTrackMuted { Project = project, Track = track, Muted = muted }));
    }

    /// <summary>Sets a track's fader to an absolute gain, as one gesture: a drag is one undo step.</summary>
    public Task<EditResult> SetVolumeAsync(TrackId track, double gain)
    {
        return EditRunner.RunInGestureAsync(
            live,
            (project, gesture) => live.SendAsync(new SetTrackVolume { Project = project, Track = track, Volume = gain }, gesture));
    }

    /// <summary>Sets a track's pan from -1 to 1, as one gesture: a drag is one undo step.</summary>
    public Task<EditResult> SetPanAsync(TrackId track, double pan)
    {
        return EditRunner.RunInGestureAsync(
            live,
            (project, gesture) => live.SendAsync(new SetTrackPan { Project = project, Track = track, Pan = pan }, gesture));
    }

    /// <summary>Solos or unsolos a track.</summary>
    public Task<EditResult> SetSoloedAsync(TrackId track, bool soloed)
    {
        return RunAsync(project => live.SendAsync(new SetTrackSoloed { Project = project, Track = track, Soloed = soloed }));
    }

    /// <summary>Changes arrangement placement and snapping together without overwriting the ruler.</summary>
    public Task<EditResult> SetPlacementAsync(EditMode? mode, string? grid) => RunAsync(
        project => live.SendAsync(new SetProjectView { Project = project, EditMode = mode, Grid = grid }));

    /// <summary>Turns the project's metronome on or off, for everyone in it.</summary>
    public Task<EditResult> SetMetronomeAsync(bool on)
    {
        return RunAsync(project => live.SendAsync(new SetMetronome { Project = project, Enabled = on }));
    }

    /// <summary>Copies an audio or MIDI clip with the placement chosen by Core.</summary>
    public Task<EditResult> DuplicateClipAsync(ClipId clip) => EditRunner.RunInGestureAsync(
        live, (project, gesture) => live.SendAsync(new DuplicateClip { Project = project, Clip = clip }, gesture));

    /// <summary>Splits an audio clip at the playhead in seconds.</summary>
    public Task<EditResult> SplitClipAsync(ClipId clip, double at) => EditRunner.RunInGestureAsync(
        live, (project, gesture) => live.SendAsync(new SplitClip { Project = project, Clip = clip, At = at }, gesture));

    /// <summary>Deletes a clip using the project's edit mode.</summary>
    public Task<EditResult> DeleteClipAsync(ClipId clip) => EditRunner.RunInGestureAsync(
        live, (project, gesture) => live.SendAsync(new DeleteClip { Project = project, Clip = clip }, gesture));

    /// <summary>Crossfades the selected tracks in one undo step.</summary>
    public Task<EditResult> CrossfadeRangeAsync(ArrangementRange range)
    {
        ArgumentNullException.ThrowIfNull(range);
        return EditRunner.RunInGestureAsync(live, (project, gesture) => live.SendAsync(
            new CrossfadeRange { Project = project, Start = range.Start, End = range.End, Tracks = range.Tracks }, gesture));
    }

    /// <summary>Copies or cuts a selection into this connection's clipboard.</summary>
    public Task<EditResult> CopyRangeAsync(ArrangementRange range, bool cut)
    {
        ArgumentNullException.ThrowIfNull(range);
        return RunAsync(project => live.SendAsync(new CopyRange
        {
            Project = project,
            Start = range.Start,
            End = range.End,
            Tracks = range.Tracks,
            Cut = cut,
        }));
    }

    /// <summary>Places the copied selection at the left edge of the new interval.</summary>
    public Task<EditResult> PasteRangeAsync(ArrangementRange range)
    {
        ArgumentNullException.ThrowIfNull(range);
        return RunAsync(project => live.SendAsync(new PasteRange { Project = project, Start = range.Start, Tracks = range.Tracks }));
    }

    /// <summary>Removes one interval on the selected tracks, using the project's gap rule.</summary>
    public Task<EditResult> DeleteRangeAsync(ArrangementRange range)
    {
        ArgumentNullException.ThrowIfNull(range);
        return EditRunner.RunInGestureAsync(live, (project, gesture) => live.SendAsync(
            new DeleteRange { Project = project, Start = range.Start, End = range.End, Tracks = range.Tracks }, gesture));
    }

    /// <summary>Places a copy of the selected audio from the take over the other layers at the same time.</summary>
    public Task<EditResult> UseTakeAsync(TrackId track, ClipId clip, ArrangementRange range)
    {
        ArgumentNullException.ThrowIfNull(range);
        return EditRunner.RunInGestureAsync(live, (project, gesture) => live.SendAsync(
            new UseTake { Project = project, Track = track, Clip = clip, Start = range.Start, End = range.End }, gesture));
    }

    /// <summary>Splits the selected tracks at the two edges as a single edit.</summary>
    public Task<EditResult> SplitRangeAsync(ArrangementRange range)
    {
        ArgumentNullException.ThrowIfNull(range);
        return EditRunner.RunInGestureAsync(live, (project, gesture) => live.SendAsync(
            new SplitAtRange { Project = project, Start = range.Start, End = range.End, Tracks = range.Tracks }, gesture));
    }

    /// <summary>Moves a clip to an absolute start, and to another track when one is given: one gesture, one command, one undo step.</summary>
    public Task<EditResult> MoveClipAsync(ClipId clip, double start, TrackId? track)
    {
        return RunAsync(async project =>
        {
            string gesture = live.NewGesture();
            try
            {
                return await live.SendAsync(new MoveClip { Project = project, Clip = clip, Start = start, Track = track }, gesture);
            }
            finally
            {
                await live.EndGestureAsync(gesture);
            }
        });
    }

    /// <summary>Plays the complete conformed file, conditional on the cut and target tempo used to render it.</summary>
    public Task<EditResult> ConformAsync(AudioClip clip, MediaSummary file, double bpm)
    {
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentNullException.ThrowIfNull(file);
        return EditRunner.RunInGestureAsync(live, (project, gesture) => live.SendAsync(
            new ConformClip
            {
                Project = project,
                Clip = clip.Id,
                Original = clip.Media,
                Offset = clip.Offset,
                Length = ClipRules.VisibleLength(clip),
                TargetBpm = bpm,
                Media = MediaId.From(file.Id),
                Duration = file.Duration,
            }, gesture));
    }

    /// <summary>Replaces one clip's media with the duration measured by the library.</summary>
    public Task<EditResult> ReplaceClipAsync(MediaReplacement change)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (live.Document?.Id != change.Project)
        {
            return Task.FromResult(EditResult.Refused("The project changed. Select the clip again."));
        }
        return EditRunner.RunInGestureAsync(live, (project, gesture) => live.SendAsync(
            new ReplaceClipMedia
            {
                Project = project,
                Clip = change.Clip.Id,
                Media = MediaId.From(change.File.Id),
                Duration = change.File.Duration,
            }, gesture));
    }

    /// <summary>Adds a media file as a clip: one gesture of one command, one undo step, with the duration the server measured.</summary>
    public Task<EditResult> AddClipAsync(MediaPlacement placement)
    {
        string name = Path.GetFileNameWithoutExtension(placement.File.Name);
        return RunAsync(async project =>
        {
            string gesture = live.NewGesture();
            try
            {
                return await live.SendAsync(
                    new AddClip
                    {
                        Project = project,
                        Track = placement.Track,
                        Media = MediaId.From(placement.File.Id),
                        Duration = placement.File.Duration,
                        Start = placement.Start,
                        Name = string.IsNullOrWhiteSpace(name) ? null : name,
                    },
                    gesture);
            }
            finally
            {
                await live.EndGestureAsync(gesture);
            }
        });
    }

    /// <summary>Sets the project tempo, as one gesture of one command: a drag or a typed value is one undo step.</summary>
    public Task<EditResult> SetTempoAsync(double bpm)
    {
        return EditRunner.RunInGestureAsync(live, (project, gesture) => live.SendAsync(new SetTempoBpm { Project = project, Bpm = bpm }, gesture));
    }

    /// <summary>Starts a new tempo at a time in seconds without moving material on the timeline.</summary>
    public Task<EditResult> AddTempoChangeAsync(double time, double bpm)
    {
        return EditRunner.RunInGestureAsync(live, (project, gesture) =>
            live.SendAsync(new AddTempoChange { Project = project, Time = time, Bpm = bpm }, gesture));
    }

    /// <summary>Sets the tempo of a change after the project start.</summary>
    public Task<EditResult> SetChangeBpmAsync(TempoChangeId change, double bpm)
    {
        return RunAsync(project => live.SendAsync(new SetTempoChangeBpm { Project = project, Change = change, Bpm = bpm }));
    }

    /// <summary>Moves one tempo change to a time in seconds.</summary>
    public Task<EditResult> MoveTempoChangeAsync(TempoChangeId change, double time)
    {
        return RunAsync(project => live.SendAsync(new MoveTempoChange { Project = project, Change = change, Time = time }));
    }

    /// <summary>Deletes a tempo change, extending the preceding tempo.</summary>
    public Task<EditResult> RemoveTempoChangeAsync(TempoChangeId change)
    {
        return RunAsync(project => live.SendAsync(new RemoveTempoChange { Project = project, Change = change }));
    }

    /// <summary>Sets the project's time signature, as one gesture of one command.</summary>
    public Task<EditResult> SetTimeSignatureAsync(int numerator, int denominator)
    {
        return EditRunner.RunInGestureAsync(
            live,
            (project, gesture) => live.SendAsync(
                new SetTimeSignature { Project = project, Numerator = numerator, Denominator = denominator },
                gesture));
    }

    /// <summary>Adds a marker at a time with the server's default name, as one gesture of one command; its id is in
    /// <see cref="EditResult.Created"/>.</summary>
    public Task<EditResult> AddMarkerAsync(double time)
    {
        return EditRunner.RunInGestureAsync(live, (project, gesture) => live.SendAsync(new AddMarker { Project = project, Time = time }, gesture));
    }

    /// <summary>Renames a marker.</summary>
    public Task<EditResult> RenameMarkerAsync(MarkerId marker, string name)
    {
        return RunAsync(project => live.SendAsync(new RenameMarker { Project = project, Marker = marker, Name = name }));
    }

    /// <summary>Moves the marker to an absolute time in seconds.</summary>
    public Task<EditResult> MoveMarkerAsync(MarkerId marker, double time)
    {
        return RunAsync(project => live.SendAsync(new MoveMarker { Project = project, Marker = marker, Time = time }));
    }

    /// <summary>Sets a marker's colour from the project palette.</summary>
    public Task<EditResult> SetMarkerColorAsync(MarkerId marker, string color)
    {
        return RunAsync(project => live.SendAsync(new SetMarkerColor { Project = project, Marker = marker, Color = color }));
    }

    /// <summary>Removes a marker.</summary>
    public Task<EditResult> RemoveMarkerAsync(MarkerId marker)
    {
        return RunAsync(project => live.SendAsync(new RemoveMarker { Project = project, Marker = marker }));
    }

    /// <summary>Goes back one undo step for everyone in the project.</summary>
    public Task<EditResult> UndoAsync() => RunAsync(_ => live.UndoAsync());

    /// <summary>Goes forward one redo step for everyone in the project.</summary>
    public Task<EditResult> RedoAsync() => RunAsync(_ => live.RedoAsync());

    private Task<EditResult> RunAsync(Func<ProjectId, Task<CommandReply>> send) => EditRunner.RunAsync(live, send);
}
