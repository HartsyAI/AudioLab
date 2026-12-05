using System.Text.Json;
using System.Text.Json.Nodes;

namespace AudioLab.Core.Model;

/// <summary>Turns a version 3 project, as the SwarmUI extension saved it, into a version 4 document. It is a pure function of its inputs: it reads text, allocates the ids through the service it is given, and maps each blob key to the media the caller has already stored. It refuses, with a message, anything it cannot keep; it never guesses a value.</summary>
/// <remarks>
/// Kept as in the extension's own restore: tempo entries with a time or tempo that is not above zero are dropped, a
/// project with no name is named "Untitled project", and no track is armed or monitoring after opening. A send to a
/// track that is not in the project is dropped. Track and clip ids are new; the saved ids only link the parts together
/// while the migration runs. The delay effect had no sync or division in version 3, so it takes the version 4 defaults.
/// </remarks>
public static class ProjectMigration
{
    /// <summary>The name given to a project that has none.</summary>
    public const string DefaultName = "Untitled project";

    private const int SavedVersion = 3;

    private static readonly HashSet<string> _topLevel =
    [
        "version", "projectName", "bpm", "tempoMap", "masterLimiterEnabled", "timeSignature", "masterVolume", "rulerMode",
        "snapEnabled", "editMode", "gridValue", "markers", "sections", "groups", "metronome", "beatPattern", "tracks",
    ];

    private static readonly HashSet<string> _track =
    [
        "id", "name", "volume", "pan", "muted", "soloed", "groupId", "icon", "armed", "monitor", "input", "takeCount", "kind",
        "instrument", "midiClips", "color", "height", "fx", "automation", "automationVisible", "automationParam",
        "automationMode", "sends", "clips",
    ];

    private static readonly HashSet<string> _clip =
    [
        "id", "blobKey", "name", "startTime", "duration", "offset", "trimEnd", "gain", "fadeIn", "fadeOut", "muted", "color", "meta",
    ];

    private static readonly HashSet<string> _midiClip = ["id", "name", "startTime", "length", "notes", "cc", "muted", "color"];

    /// <summary>The parameters each effect type of version 3 carries; any other parameter is refused, not dropped.</summary>
    private static readonly Dictionary<string, string[]> _effectParameters = new()
    {
        ["eq"] = ["hpFreq", "lowGain", "lowFreq", "midGain", "midFreq", "midQ", "highGain", "highFreq", "lpFreq"],
        ["compressor"] = ["threshold", "knee", "ratio", "attack", "release", "makeup"],
        ["reverb"] = ["size", "decay", "predelay", "mix"],
        ["delay"] = ["time", "feedback", "tone", "mix"],
        ["saturation"] = ["drive", "trim", "mix"],
    };

    private static readonly HashSet<string> _synth =
    [
        "type", "preset", "osc1", "osc2", "ratio2", "mix2", "detune", "cutoff", "resonance", "filterEnv", "attack", "decay",
        "sustain", "release", "gain",
    ];

    private static readonly HashSet<string> _sampler =
    [
        "type", "name", "sampleKey", "sampleName", "rootNote", "attack", "release", "gain", "oneShot",
    ];

    /// <summary>Migrates a version 3 project.</summary>
    /// <param name="json">The saved project text.</param>
    /// <param name="id">The id the server gives the project.</param>
    /// <param name="owner">The user who owns the project.</param>
    /// <param name="ids">The id service that allocates every id in the result.</param>
    /// <param name="media">Each blob key of the saved project mapped to the media the caller stored for it.</param>
    /// <returns>A version 4 document that passes <see cref="ProjectValidator"/>.</returns>
    /// <exception cref="ProjectFormatException">The text is not a version 3 project this migration can keep, or the result is invalid.</exception>
    public static ProjectDocument FromVersion3(
        string json,
        ProjectId id,
        UserId owner,
        IIdService ids,
        IReadOnlyDictionary<string, MediaId> media)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(media);

        JsonElement root;
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            root = document.RootElement.Clone();
        }
        catch (JsonException exception)
        {
            throw Refused("The project is not valid JSON.", exception);
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            throw Refused("A project is a JSON object.");
        }

        RequireVersion(root);
        Known(root, _topLevel, "The project");

        Migrator migrator = new(ids, media);
        ProjectDocument result = migrator.Build(root, id, owner);
        IReadOnlyList<string> problems = ProjectValidator.Validate(result);
        if (problems.Count > 0)
        {
            throw new ProjectFormatException("The migrated project is not valid.", problems);
        }

        return result;
    }

    private static void RequireVersion(JsonElement root)
    {
        if (!root.TryGetProperty("version", out JsonElement version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int number))
        {
            throw Refused("The project has no version number, so it cannot be migrated.");
        }

        if (number == ProjectDocument.CurrentVersion)
        {
            throw Refused("The project is already version 4; it is read as it is, not migrated.");
        }

        if (number != SavedVersion)
        {
            throw Refused($"Version {number} projects are not migrated. Only version 3 projects are.");
        }
    }

    private static ProjectFormatException Refused(string message, Exception? inner = null)
    {
        return new ProjectFormatException(message, null, inner);
    }

    private static void Known(JsonElement obj, HashSet<string> known, string where)
    {
        foreach (JsonProperty property in obj.EnumerateObject())
        {
            if (!known.Contains(property.Name))
            {
                throw Refused($"{where} has a field \"{property.Name}\" that version 4 cannot keep.");
            }
        }
    }

    private static JsonElement Member(JsonElement obj, string name, string where)
    {
        if (!obj.TryGetProperty(name, out JsonElement value))
        {
            throw Refused($"{where} has no \"{name}\".");
        }

        return value;
    }

    private static JsonElement? Optional(JsonElement obj, string name)
    {
        return obj.TryGetProperty(name, out JsonElement value) && value.ValueKind != JsonValueKind.Null ? value : null;
    }

    private static string Text(JsonElement value, string where)
    {
        return value.ValueKind == JsonValueKind.String ? value.GetString()! : throw Refused($"{where} must be text.");
    }

    private static double Number(JsonElement value, string where)
    {
        return value.ValueKind == JsonValueKind.Number ? value.GetDouble() : throw Refused($"{where} must be a number.");
    }

    private static int Integer(JsonElement value, string where)
    {
        return value.TryGetInt32(out int number) ? number : throw Refused($"{where} must be a whole number.");
    }

    private static bool Flag(JsonElement value, string where)
    {
        return value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : throw Refused($"{where} must be true or false.");
    }

    private static IReadOnlyList<JsonElement> Items(JsonElement value, string where)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            throw Refused($"{where} must be a list.");
        }

        return value.EnumerateArray().ToList();
    }

    private static string? OptionalText(JsonElement obj, string name, string where)
    {
        JsonElement? value = Optional(obj, name);
        return value is { } present ? Text(present, $"{where} \"{name}\"") : null;
    }

    private static OscillatorWave Wave(JsonElement value, string where)
    {
        return Text(value, where) switch
        {
            "sine" => OscillatorWave.Sine,
            "triangle" => OscillatorWave.Triangle,
            "square" => OscillatorWave.Square,
            "sawtooth" => OscillatorWave.Sawtooth,
            _ => throw Refused($"{where} is not an oscillator wave the version 4 model has."),
        };
    }

    private static T Choice<T>(JsonElement value, string where, params (string Name, T Value)[] choices)
    {
        string text = Text(value, where);
        foreach ((string name, T choice) in choices)
        {
            if (name == text)
            {
                return choice;
            }
        }

        throw Refused($"{where} \"{text}\" is not one the version 4 model has.");
    }

    /// <summary>Builds the document; one instance holds the id maps for one migration.</summary>
    private sealed class Migrator
    {
        private readonly IIdService _ids;
        private readonly IReadOnlyDictionary<string, MediaId> _media;
        private readonly Dictionary<string, TrackId> _tracks = [];
        private readonly Dictionary<string, GroupId> _groups = [];
        private readonly Dictionary<string, ClipId> _clips = [];

        public Migrator(IIdService ids, IReadOnlyDictionary<string, MediaId> media)
        {
            _ids = ids;
            _media = media;
        }

        public ProjectDocument Build(JsonElement root, ProjectId id, UserId owner)
        {
            string name = OptionalText(root, "projectName", "The project") is { Length: > 0 } saved ? saved : DefaultName;
            string timeSignatureWhere = "The time signature";
            IReadOnlyList<JsonElement> signature = Items(Member(root, "timeSignature", "The project"), timeSignatureWhere);
            if (signature.Count != 2)
            {
                throw Refused($"{timeSignatureWhere} has two numbers, the numerator and the denominator.");
            }

            bool snap = Optional(root, "snapEnabled") is not { } snapValue || Flag(snapValue, "The snap setting");
            string? savedEdit = OptionalText(root, "editMode", "The project");
            EditMode edit = savedEdit switch
            {
                "slip" => EditMode.Slip,
                "grid" => EditMode.Grid,
                "shuffle" => EditMode.Shuffle,
                _ => snap ? EditMode.Grid : EditMode.Slip,
            };
            JsonElement? rulerMode = Optional(root, "rulerMode");
            RulerMode ruler = rulerMode is { } rulerValue
                ? Choice(rulerValue, "The ruler mode", ("time", RulerMode.Time), ("beats", RulerMode.Beats))
                : RulerMode.Time;

            IReadOnlyList<JsonElement> savedTracks = Items(Member(root, "tracks", "The project"), "The tracks");
            foreach (JsonElement savedTrack in savedTracks)
            {
                string savedId = Text(Member(savedTrack, "id", "A track"), "A track's id");
                if (_tracks.ContainsKey(savedId))
                {
                    throw Refused($"Two tracks share the id \"{savedId}\".");
                }

                _tracks[savedId] = _ids.Next<TrackId>();
            }

            foreach (JsonElement savedTrack in savedTracks)
            {
                foreach (JsonElement clip in Items(Member(savedTrack, "clips", "A track"), "A track's clips").Concat(Items(Member(savedTrack, "midiClips", "A track"), "A track's MIDI clips")))
                {
                    string savedClip = Text(Member(clip, "id", "A clip"), "A clip's id");
                    if (_clips.ContainsKey(savedClip))
                    {
                        throw Refused($"Two clips share the id \"{savedClip}\".");
                    }

                    _clips[savedClip] = _ids.Next<ClipId>();
                }
            }

            ValueList<TrackGroup> groups = Groups(Member(root, "groups", "The project"));
            ValueList<Track> tracks = new(savedTracks.Select(TrackOf));

            return new ProjectDocument
            {
                Version = ProjectDocument.CurrentVersion,
                Id = id,
                Owner = owner,
                Name = name,
                Bpm = Number(Member(root, "bpm", "The project"), "The tempo"),
                TempoMap = TempoMap(Member(root, "tempoMap", "The project")),
                TimeSignature = new TimeSignature(Integer(signature[0], "The numerator"), Integer(signature[1], "The denominator")),
                MasterVolume = Number(Member(root, "masterVolume", "The project"), "The master volume"),
                MasterLimiter = Optional(root, "masterLimiterEnabled") is not { } limiter || Flag(limiter, "The limiter setting"),
                Metronome = Optional(root, "metronome") is { } metronome && Flag(metronome, "The metronome setting"),
                Markers = Markers(Member(root, "markers", "The project")),
                Sections = Sections(Member(root, "sections", "The project")),
                Groups = groups,
                BeatPattern = BeatPatternOf(Member(root, "beatPattern", "The project")),
                Tracks = tracks,
                View = new ProjectView
                {
                    Ruler = ruler,
                    EditMode = edit,
                    Grid = OptionalText(root, "gridValue", "The project") ?? "auto",
                },
            };
        }

        private ValueList<TempoChange> TempoMap(JsonElement value)
        {
            List<TempoChange> changes = [];
            foreach (JsonElement entry in Items(value, "The tempo map"))
            {
                double time = Number(Member(entry, "t", "A tempo change"), "A tempo change's time");
                double bpm = Number(Member(entry, "bpm", "A tempo change"), "A tempo change's tempo");
                if (time > 0 && bpm > 0)
                {
                    changes.Add(new TempoChange(_ids.Next<TempoChangeId>(), time, bpm));
                }
            }

            return new ValueList<TempoChange>(changes);
        }

        private ValueList<Marker> Markers(JsonElement value)
        {
            List<Marker> markers = [];
            foreach (JsonElement entry in Items(value, "The markers"))
            {
                markers.Add(new Marker
                {
                    Id = _ids.Next<MarkerId>(),
                    Time = Number(Member(entry, "time", "A marker"), "A marker's time"),
                    Name = Text(Member(entry, "name", "A marker"), "A marker's name"),
                    Color = OptionalText(entry, "color", "A marker"),
                });
            }

            return new ValueList<Marker>(markers);
        }

        private ValueList<Section> Sections(JsonElement value)
        {
            List<Section> sections = [];
            IReadOnlyList<JsonElement> saved = Items(value, "The sections");
            for (int index = 0; index < saved.Count; index++)
            {
                JsonElement entry = saved[index];
                sections.Add(new Section
                {
                    Id = _ids.Next<SectionId>(),
                    Start = Number(Member(entry, "start", "A section"), "A section's start"),
                    End = Number(Member(entry, "end", "A section"), "A section's end"),
                    Name = Text(Member(entry, "name", "A section"), "A section's name"),
                    Color = OptionalText(entry, "color", "A section") ?? ProjectDefaults.SectionColor(index),
                });
            }

            return new ValueList<Section>(sections);
        }

        private ValueList<TrackGroup> Groups(JsonElement value)
        {
            List<TrackGroup> groups = [];
            IReadOnlyList<JsonElement> saved = Items(value, "The groups");
            for (int index = 0; index < saved.Count; index++)
            {
                JsonElement entry = saved[index];
                string savedId = Text(Member(entry, "id", "A group"), "A group's id");
                if (_groups.ContainsKey(savedId))
                {
                    throw Refused($"Two groups share the id \"{savedId}\".");
                }

                GroupId id = _ids.Next<GroupId>();
                _groups[savedId] = id;
                groups.Add(new TrackGroup
                {
                    Id = id,
                    Name = Text(Member(entry, "name", "A group"), "A group's name"),
                    Color = OptionalText(entry, "color", "A group") ?? ProjectDefaults.TrackColor(index),
                    Collapsed = Flag(Member(entry, "collapsed", "A group"), "A group's collapsed"),
                    Tint = Flag(Member(entry, "tint", "A group"), "A group's tint"),
                    Muted = Flag(Member(entry, "muted", "A group"), "A group's muted"),
                    Soloed = Flag(Member(entry, "soloed", "A group"), "A group's soloed"),
                    Volume = Number(Member(entry, "volume", "A group"), "A group's volume"),
                });
            }

            return new ValueList<TrackGroup>(groups);
        }

        private BeatPattern BeatPatternOf(JsonElement value)
        {
            List<BeatLane> lanes = [];
            foreach (JsonElement lane in Items(Member(value, "lanes", "The beat pattern"), "The beat lanes"))
            {
                string? blobKey = OptionalText(lane, "blobKey", "A beat lane");
                lanes.Add(new BeatLane
                {
                    Id = _ids.Next<BeatLaneId>(),
                    Name = Text(Member(lane, "name", "A beat lane"), "A beat lane's name"),
                    Media = blobKey is null ? null : MediaFor(blobKey, "A beat lane"),
                    Gain = Number(Member(lane, "gain", "A beat lane"), "A beat lane's gain"),
                    Steps = new ValueList<bool>(Items(Member(lane, "steps", "A beat lane"), "A beat lane's steps").Select(step => Flag(step, "A beat step"))),
                });
            }

            return new BeatPattern
            {
                Steps = Integer(Member(value, "steps", "The beat pattern"), "The beat steps"),
                Swing = Number(Member(value, "swing", "The beat pattern"), "The beat swing"),
                Lanes = new ValueList<BeatLane>(lanes),
            };
        }

        private Track TrackOf(JsonElement saved)
        {
            Known(saved, _track, "A track");
            string where = "A track";
            string savedId = Text(Member(saved, "id", where), "A track's id");
            TrackKind kind = Choice(Member(saved, "kind", where), "A track's kind", ("audio", TrackKind.Audio), ("instrument", TrackKind.Instrument), ("bus", TrackKind.Bus));
            Instrument? instrument = Optional(saved, "instrument") is { } instrumentValue ? InstrumentOf(instrumentValue) : null;
            if (kind == TrackKind.Instrument && instrument is null)
            {
                throw Refused("An instrument track has no instrument.");
            }

            JsonElement heightValue = Optional(saved, "height") ?? default;
            int height = heightValue.ValueKind == JsonValueKind.Number ? (int)Math.Round(heightValue.GetDouble()) : 100;

            return new Track
            {
                Id = _tracks[savedId],
                Name = Text(Member(saved, "name", where), "A track's name"),
                Kind = kind,
                Color = Text(Member(saved, "color", where), "A track's color"),
                Volume = Number(Member(saved, "volume", where), "A track's volume"),
                Pan = Number(Member(saved, "pan", where), "A track's pan"),
                Muted = Flag(Member(saved, "muted", where), "A track's muted"),
                Soloed = Flag(Member(saved, "soloed", where), "A track's soloed"),
                Armed = false,
                Monitor = false,
                Group = GroupOf(saved),
                Icon = OptionalText(saved, "icon", where),
                Input = Input(Member(saved, "input", where)),
                TakeCount = Integer(Member(saved, "takeCount", where), "A track's take count"),
                Instrument = instrument,
                Clips = new ValueList<AudioClip>(Items(Member(saved, "clips", where), "A track's clips").Select(ClipOf)),
                MidiClips = new ValueList<MidiClip>(Items(Member(saved, "midiClips", where), "A track's MIDI clips").Select(MidiClipOf)),
                Effects = new ValueList<Effect>(Items(Member(saved, "fx", where), "A track's effects").Select(EffectOf)),
                Automation = Automation(saved),
                Sends = new ValueList<Send>(Sends(Member(saved, "sends", where))),
                View = new TrackView
                {
                    Height = height,
                    AutomationVisible = Flag(Member(saved, "automationVisible", where), "A track's automation visibility"),
                    AutomationParameter = Choice(Member(saved, "automationParam", where), "A track's automation parameter", ("volume", AutomationParameter.Volume), ("pan", AutomationParameter.Pan)),
                },
            };
        }

        private GroupId? GroupOf(JsonElement saved)
        {
            JsonElement? value = Optional(saved, "groupId");
            if (value is not { } present)
            {
                return null;
            }

            string savedGroup = Text(present, "A track's group");
            return _groups.TryGetValue(savedGroup, out GroupId group) ? group : null;
        }

        private static TrackInput Input(JsonElement value)
        {
            string? device = value.TryGetProperty("deviceId", out JsonElement deviceValue) && deviceValue.ValueKind == JsonValueKind.String ? deviceValue.GetString() : null;
            JsonElement channels = Member(value, "channels", "A track's input");
            if (channels.ValueKind == JsonValueKind.Number)
            {
                return new TrackInput(device, InputChannelMode.Single, Integer(channels, "An input channel"));
            }

            return new TrackInput(device, Choice(channels, "An input channel", ("mono", InputChannelMode.Mono), ("stereo", InputChannelMode.Stereo)));
        }

        private AudioClip ClipOf(JsonElement saved)
        {
            Known(saved, _clip, "A clip");
            string where = "A clip";
            return new AudioClip
            {
                Id = _clips[Text(Member(saved, "id", where), "A clip's id")],
                Name = Text(Member(saved, "name", where), "A clip's name"),
                Media = MediaFor(Text(Member(saved, "blobKey", where), "A clip's blob key"), where),
                Start = Number(Member(saved, "startTime", where), "A clip's start"),
                Duration = Number(Member(saved, "duration", where), "A clip's duration"),
                Offset = Number(Member(saved, "offset", where), "A clip's offset"),
                TrimEnd = Number(Member(saved, "trimEnd", where), "A clip's trim end"),
                Gain = Number(Member(saved, "gain", where), "A clip's gain"),
                FadeIn = Number(Member(saved, "fadeIn", where), "A clip's fade in"),
                FadeOut = Number(Member(saved, "fadeOut", where), "A clip's fade out"),
                Muted = Flag(Member(saved, "muted", where), "A clip's muted"),
                Color = OptionalText(saved, "color", where),
                Meta = Optional(saved, "meta") is { } meta ? ClipMetaOf(meta) : null,
            };
        }

        private MidiClip MidiClipOf(JsonElement saved)
        {
            Known(saved, _midiClip, "A MIDI clip");
            string where = "A MIDI clip";
            List<MidiNote> notes = [];
            NoteId noteId = NoteId.First;
            foreach (JsonElement note in Items(Member(saved, "notes", where), "A MIDI clip's notes"))
            {
                notes.Add(new MidiNote(
                    noteId,
                    Integer(Member(note, "pitch", "A note"), "A note's pitch"),
                    Number(Member(note, "start", "A note"), "A note's start"),
                    Number(Member(note, "dur", "A note"), "A note's duration"),
                    Integer(Member(note, "vel", "A note"), "A note's velocity")));
                noteId = noteId.Next();
            }

            List<MidiControlChange> changes = [];
            foreach (JsonElement change in Items(Member(saved, "cc", where), "A MIDI clip's controller changes"))
            {
                changes.Add(new MidiControlChange(
                    Number(Member(change, "t", "A controller change"), "A controller change's time"),
                    Integer(Member(change, "n", "A controller change"), "A controller change's controller"),
                    Integer(Member(change, "v", "A controller change"), "A controller change's value")));
            }

            return new MidiClip
            {
                Id = _clips[Text(Member(saved, "id", where), "A MIDI clip's id")],
                Name = Text(Member(saved, "name", where), "A MIDI clip's name"),
                Start = Number(Member(saved, "startTime", where), "A MIDI clip's start"),
                Length = Number(Member(saved, "length", where), "A MIDI clip's length"),
                NextNoteId = noteId,
                Notes = new ValueList<MidiNote>(notes),
                ControlChanges = new ValueList<MidiControlChange>(changes),
                Muted = Flag(Member(saved, "muted", where), "A MIDI clip's muted"),
                Color = OptionalText(saved, "color", where),
            };
        }

        private Effect EffectOf(JsonElement saved)
        {
            string where = "An effect";
            string type = Text(Member(saved, "type", where), "An effect's type");
            bool enabled = Flag(Member(saved, "enabled", where), "An effect's enabled");
            JsonElement parameters = Member(saved, "params", where);
            if (!_effectParameters.TryGetValue(type, out string[]? names))
            {
                throw Refused($"An effect of type \"{type}\" is not one the version 4 model has.");
            }

            Known(parameters, new HashSet<string>(names), "An effect's parameters");
            EffectId id = _ids.Next<EffectId>();
            return type switch
            {
                "eq" => new EqEffect
                {
                    Id = id,
                    Enabled = enabled,
                    HpFreq = Parameter(parameters, "hpFreq"),
                    LowGain = Parameter(parameters, "lowGain"),
                    LowFreq = Parameter(parameters, "lowFreq"),
                    MidGain = Parameter(parameters, "midGain"),
                    MidFreq = Parameter(parameters, "midFreq"),
                    MidQ = Parameter(parameters, "midQ"),
                    HighGain = Parameter(parameters, "highGain"),
                    HighFreq = Parameter(parameters, "highFreq"),
                    LpFreq = Parameter(parameters, "lpFreq"),
                },
                "compressor" => new CompressorEffect
                {
                    Id = id,
                    Enabled = enabled,
                    Threshold = Parameter(parameters, "threshold"),
                    Knee = Parameter(parameters, "knee"),
                    Ratio = Parameter(parameters, "ratio"),
                    Attack = Parameter(parameters, "attack"),
                    Release = Parameter(parameters, "release"),
                    Makeup = Parameter(parameters, "makeup"),
                },
                "reverb" => new ReverbEffect
                {
                    Id = id,
                    Enabled = enabled,
                    Size = Parameter(parameters, "size"),
                    Decay = Parameter(parameters, "decay"),
                    Predelay = Parameter(parameters, "predelay"),
                    Mix = Parameter(parameters, "mix"),
                },
                "delay" => new DelayEffect
                {
                    Id = id,
                    Enabled = enabled,
                    Time = Parameter(parameters, "time"),
                    Sync = false,
                    Division = "1/4",
                    Feedback = Parameter(parameters, "feedback"),
                    Tone = Parameter(parameters, "tone"),
                    Mix = Parameter(parameters, "mix"),
                },
                "saturation" => new SaturationEffect
                {
                    Id = id,
                    Enabled = enabled,
                    Drive = Parameter(parameters, "drive"),
                    Trim = Parameter(parameters, "trim"),
                    Mix = Parameter(parameters, "mix"),
                },
                _ => throw Refused($"An effect of type \"{type}\" is not one the version 4 model has."),
            };
        }

        private static double Parameter(JsonElement parameters, string name)
        {
            return Number(Member(parameters, name, "An effect's parameters"), $"The effect parameter \"{name}\"");
        }

        private Instrument InstrumentOf(JsonElement value)
        {
            string type = Text(Member(value, "type", "An instrument"), "An instrument's type");
            if (type == "synth")
            {
                Known(value, _synth, "A synth");
                return new SynthInstrument
                {
                    Preset = Text(Member(value, "preset", "A synth"), "A synth's preset"),
                    Osc1 = Wave(Member(value, "osc1", "A synth"), "A synth's first oscillator"),
                    Osc2 = Wave(Member(value, "osc2", "A synth"), "A synth's second oscillator"),
                    Ratio2 = Number(Member(value, "ratio2", "A synth"), "A synth's second ratio"),
                    Mix2 = Number(Member(value, "mix2", "A synth"), "A synth's second mix"),
                    Detune = Number(Member(value, "detune", "A synth"), "A synth's detune"),
                    Cutoff = Number(Member(value, "cutoff", "A synth"), "A synth's cutoff"),
                    Resonance = Number(Member(value, "resonance", "A synth"), "A synth's resonance"),
                    FilterEnv = Number(Member(value, "filterEnv", "A synth"), "A synth's filter envelope"),
                    Attack = Number(Member(value, "attack", "A synth"), "A synth's attack"),
                    Decay = Number(Member(value, "decay", "A synth"), "A synth's decay"),
                    Sustain = Number(Member(value, "sustain", "A synth"), "A synth's sustain"),
                    Release = Number(Member(value, "release", "A synth"), "A synth's release"),
                    Gain = Number(Member(value, "gain", "A synth"), "A synth's gain"),
                };
            }

            if (type == "sampler")
            {
                Known(value, _sampler, "A sampler");
                string? sampleKey = OptionalText(value, "sampleKey", "A sampler");
                return new SamplerInstrument
                {
                    Name = Text(Member(value, "name", "A sampler"), "A sampler's name"),
                    Sample = sampleKey is null ? null : MediaFor(sampleKey, "A sampler"),
                    SampleName = Text(Member(value, "sampleName", "A sampler"), "A sampler's sample name"),
                    RootNote = Integer(Member(value, "rootNote", "A sampler"), "A sampler's root note"),
                    Attack = Number(Member(value, "attack", "A sampler"), "A sampler's attack"),
                    Release = Number(Member(value, "release", "A sampler"), "A sampler's release"),
                    Gain = Number(Member(value, "gain", "A sampler"), "A sampler's gain"),
                    OneShot = Flag(Member(value, "oneShot", "A sampler"), "A sampler's one shot"),
                };
            }

            throw Refused($"An instrument of type \"{type}\" is not one the version 4 model has.");
        }

        private TrackAutomation Automation(JsonElement saved)
        {
            JsonElement value = Member(saved, "automation", "A track");
            return new TrackAutomation
            {
                Mode = Choice(
                    Member(saved, "automationMode", "A track"),
                    "A track's automation mode",
                    ("read", AutomationMode.Read),
                    ("touch", AutomationMode.Touch),
                    ("latch", AutomationMode.Latch),
                    ("write", AutomationMode.Write),
                    ("off", AutomationMode.Off)),
                Volume = Points(Member(value, "volume", "A track's automation")),
                Pan = Points(Member(value, "pan", "A track's automation")),
            };
        }

        private static ValueList<AutomationPoint> Points(JsonElement value)
        {
            return new ValueList<AutomationPoint>(Items(value, "An automation lane").Select(point => new AutomationPoint(
                Number(Member(point, "t", "An automation point"), "An automation point's time"),
                Number(Member(point, "v", "An automation point"), "An automation point's value"))));
        }

        private IEnumerable<Send> Sends(JsonElement value)
        {
            foreach (JsonElement saved in Items(value, "A track's sends"))
            {
                string bus = Text(Member(saved, "busId", "A send"), "A send's bus");
                if (_tracks.TryGetValue(bus, out TrackId target))
                {
                    yield return new Send(
                        target,
                        Number(Member(saved, "level", "A send"), "A send's level"),
                        Flag(Member(saved, "pre", "A send"), "A send's pre"),
                        Flag(Member(saved, "muted", "A send"), "A send's muted"));
                }
            }
        }

        private MediaId MediaFor(string blobKey, string where)
        {
            return _media.TryGetValue(blobKey, out MediaId media)
                ? media
                : throw Refused($"{where} uses the audio \"{blobKey}\", which has not been stored as media.");
        }

        private ClipMeta ClipMetaOf(JsonElement meta)
        {
            JsonObject obj = JsonNode.Parse(meta.GetRawText()) as JsonObject
                ?? throw Refused("A clip's meta is not an object.");

            // Clip references are taken out of the meta here and set again to the new ids, after the deserializer has read the rest.
            string? savedParent = null;
            if (obj["score"] is JsonObject scoreNode && scoreNode["parent"] is JsonNode parentNode)
            {
                savedParent = TextNode(parentNode, "A score's parent");
                scoreNode.Remove("parent");
            }

            string? savedStemClip = null;
            if (obj["stemOf"] is JsonObject stemNode && stemNode["clipId"] is JsonNode stemClipNode)
            {
                savedStemClip = TextNode(stemClipNode, "A stem's clip");
                stemNode.Remove("clipId");
            }

            ClipMeta clean = JsonSerializer.Deserialize(obj.ToJsonString(), ProjectJsonContext.Default.ClipMeta)
                ?? throw Refused("A clip's meta is empty.");

            ScoreMeta? cleanScore = clean.Score;
            if (savedParent is not null && cleanScore is not null)
            {
                cleanScore = cleanScore with { Parent = ClipReference(savedParent) };
            }

            StemOf? cleanStem = clean.StemOf;
            if (savedStemClip is not null && cleanStem is { } stem)
            {
                cleanStem = stem with { ClipId = ClipReference(savedStemClip) };
            }

            return clean with { Score = cleanScore, StemOf = cleanStem };
        }

        /// <summary>The new id of a saved clip, or null when the saved project has no such clip: the reference is dropped, as a send to a missing track is.</summary>
        private ClipId? ClipReference(string savedClip)
        {
            return _clips.TryGetValue(savedClip, out ClipId clip) ? clip : null;
        }

        private static string TextNode(JsonNode node, string where)
        {
            return node.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : throw Refused($"{where} must be text.");
        }
    }
}
