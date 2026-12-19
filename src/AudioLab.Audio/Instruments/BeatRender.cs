using AudioLab.Core.Model;
using AudioLab.Core.Rules;

namespace AudioLab.Audio.Instruments;

/// <summary>An isolated drum performance at the tempo of the destination. The arrangement itself is never modified or played.</summary>
public sealed class BeatRender
{
    private static readonly TrackId _track = TrackId.From("trk_pattern");

    private BeatRender(ProjectDocument project, double bpm, int repeats)
    {
        Track track = ProjectDefaults.NewTrack(
            _track, "Drums", TrackKind.Instrument, ProjectDefaults.TrackColor(0), InstrumentPresets.CreateSampler()) with
        {
            Volume = 1,
        };
        Document = project with
        {
            Tracks = [track],
            Groups = [],
            MasterVolume = 1,
            MasterLimiter = false,
            Metronome = false,
            TempoMap = [],
            Bpm = bpm,
        };
        Bpm = bpm;
        double step = BeatRules.StepSeconds(bpm);
        double pass = BeatRules.PatternSeconds(project.BeatPattern.Steps, step);
        LoopSeconds = pass;
        EndSeconds = pass * repeats + 1;
        Sources = new Factory(step, pass, repeats);
    }

    /// <summary>The isolated input for the mixer. Supply <see cref="Sources"/> to the plan.</summary>
    public ProjectDocument Document { get; }

    /// <summary>The tempo at the pattern's destination, held for every repeat.</summary>
    public double Bpm { get; }

    /// <summary>The length of a single audition loop, before the release tail.</summary>
    public double LoopSeconds { get; }

    /// <summary>The end of the last repeat plus a one-second release tail.</summary>
    public double EndSeconds { get; }

    /// <summary>Creates a fresh drum source when the mixer prepares the isolated track.</summary>
    public ITrackSourceFactory Sources { get; }

    /// <summary>Prepares a pattern. Returns null if there is no assigned hit to play.</summary>
    public static BeatRender? Prepare(ProjectDocument project, double destination, int repeats = 1)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (!double.IsFinite(destination) || destination < 0 || destination > ProjectLimits.MaxSeconds)
        {
            throw new ArgumentOutOfRangeException(nameof(destination));
        }
        if (!BeatRules.ValidRepeats(repeats))
        {
            throw new ArgumentOutOfRangeException(nameof(repeats));
        }
        return project.BeatPattern.Lanes.Any(BeatRules.Plays)
            ? new BeatRender(project, TempoMap.From(project).BpmAt(destination), repeats)
            : null;
    }

    private sealed class Factory(double step, double pass, int repeats) : ITrackSourceFactory
    {
        public ITrackSource? Create(ProjectDocument document, Track track, AudioFormat format, IPlanMedia media)
        {
            if (track.Id != _track)
            {
                return null;
            }
            List<BeatSource.Part> parts = [];
            foreach (BeatLane lane in document.BeatPattern.Lanes)
            {
                if (!BeatRules.Plays(lane) || lane.Media is not { } id || media.Get(id) is not { } sample)
                {
                    continue;
                }
                if (sample.SampleRate != format.SampleRate)
                {
                    throw new ArgumentException("The drum sample must be at the plan rate.", nameof(media));
                }
                long[] hits = Hits(lane, document.BeatPattern.Swing, format.SampleRate);
                parts.Add(new BeatSource.Part(sample, (float)lane.Gain, hits));
            }
            return new BeatSource([.. parts]);
        }

        private long[] Hits(BeatLane lane, double swing, int rate)
        {
            List<long> starts = [];
            for (int repeat = 0; repeat < repeats; repeat++)
            {
                for (int i = 0; i < lane.Steps.Count; i++)
                {
                    if (lane.Steps[i])
                    {
                        double time = repeat * pass + BeatRules.StepStart(i, step, swing);
                        starts.Add(RenderPlan.Frames(time, rate));
                    }
                }
            }
            return [.. starts];
        }
    }
}
