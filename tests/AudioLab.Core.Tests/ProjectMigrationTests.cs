using AudioLab.Core.Model;

namespace AudioLab.Core.Tests;

/// <summary>Migration from version 3 to version 4. The version 3 projects here are SYNTHETIC: they are written from the shapes the SwarmUI extension's serializeProject, serializeTrack and createClip produce. No real saved project exists to test against.</summary>
public sealed class ProjectMigrationTests
{
    private static readonly UserId _owner = UserId.From("desktop-local");
    private static readonly ProjectId _project = ProjectId.From("prj_migrated");

    private static IReadOnlyDictionary<string, MediaId> AllBlobs()
    {
        return new Dictionary<string, MediaId>
        {
            ["blob-vocal"] = MediaId.From("med_vocal"),
            ["blob-kick"] = MediaId.From("med_kick"),
            ["blob-sample"] = MediaId.From("med_sample"),
        };
    }

    /// <summary>A synthetic version 3 project with an audio track, an instrument track, a bus, and every field the migration maps.</summary>
    private static string SyntheticV3()
    {
        return """
            {
              "version": 3,
              "projectName": "Synthetic song",
              "bpm": 120,
              "tempoMap": [{"t": 8, "bpm": 96}, {"t": 0, "bpm": 50}],
              "masterLimiterEnabled": true,
              "timeSignature": [3, 4],
              "masterVolume": 0.9,
              "rulerMode": "beats",
              "snapEnabled": true,
              "editMode": "shuffle",
              "gridValue": "1/8",
              "markers": [{"id": "m1", "time": 4, "name": "Chorus", "color": null}],
              "sections": [{"id": "s1", "start": 0, "end": 8, "name": "Intro", "color": "#f4a261"}],
              "groups": [{"id": "g1", "name": "Drums", "color": "#ee6d86", "collapsed": false, "tint": true, "muted": false, "soloed": false, "volume": 1}],
              "metronome": false,
              "beatPattern": {"steps": 16, "swing": 0.1, "lanes": [{"name": "Kick", "blobKey": "blob-kick", "gain": 1, "steps": [true, false, false, false, true, false, false, false, true, false, false, false, true, false, false, false]}]},
              "tracks": [
                {
                  "id": "track-1", "name": "Vocal", "volume": 0.8, "pan": 0, "muted": false, "soloed": false, "groupId": "g1",
                  "icon": null, "armed": true, "monitor": true, "input": {"deviceId": null, "channels": "mono"}, "takeCount": 2,
                  "kind": "audio", "instrument": null, "midiClips": [], "color": "#ee6d86", "height": 100,
                  "fx": [
                    {"type": "eq", "enabled": true, "params": {"hpFreq": 80, "lowGain": 0, "lowFreq": 200, "midGain": 1, "midFreq": 1000, "midQ": 1, "highGain": 0, "highFreq": 8000, "lpFreq": 18000}},
                    {"type": "saturation", "enabled": false, "params": {"drive": 0.2, "trim": 0, "mix": 0.5}}
                  ],
                  "automation": {"volume": [{"t": 0, "v": 0.8}, {"t": 4, "v": 0.5}], "pan": []},
                  "automationVisible": false, "automationParam": "volume", "automationMode": "read",
                  "sends": [{"busId": "track-3", "level": 0.3, "pre": false, "muted": false}, {"busId": "track-99", "level": 0.2, "pre": false, "muted": false}],
                  "clips": [
                    {"id": "clip-1", "blobKey": "blob-vocal", "name": "Take 1", "startTime": 0, "duration": 8, "offset": 0, "trimEnd": 0, "gain": 1, "fadeIn": 0.01, "fadeOut": 0.02, "muted": false, "color": null, "meta": {"score": {"abc": "X:1", "label": "v1"}}},
                    {"id": "clip-2", "blobKey": "blob-vocal", "name": "Stem", "startTime": 0, "duration": 8, "offset": 0, "trimEnd": 0, "gain": 1, "fadeIn": 0, "fadeOut": 0, "muted": false, "color": null, "meta": {"stemOf": {"clipId": "clip-1", "stem": "vocals"}}}
                  ]
                },
                {
                  "id": "track-2", "name": "Keys", "volume": 0.8, "pan": 0, "muted": false, "soloed": false, "groupId": null,
                  "icon": null, "armed": false, "monitor": false, "input": {"deviceId": null, "channels": "mono"}, "takeCount": 0,
                  "kind": "instrument",
                  "instrument": {"type": "synth", "preset": "Soft Keys", "osc1": "triangle", "osc2": "sine", "ratio2": 2, "mix2": 0.25, "detune": 0, "cutoff": 3200, "resonance": 1, "filterEnv": 0.6, "attack": 0.004, "decay": 0.7, "sustain": 0.25, "release": 0.45, "gain": 0.55},
                  "midiClips": [
                    {"id": "mclip-1", "name": "Chords", "startTime": 0, "length": 8, "notes": [{"id": 1, "pitch": 60, "start": 0, "dur": 1, "vel": 100}, {"id": 2, "pitch": 64, "start": 1, "dur": 1, "vel": 90}], "cc": [{"t": 0, "n": 64, "v": 127}], "muted": false, "color": null}
                  ],
                  "color": "#4fcdb8", "height": 100, "fx": [], "automation": {"volume": [], "pan": []}, "automationVisible": false,
                  "automationParam": "volume", "automationMode": "read", "sends": [], "clips": []
                },
                {
                  "id": "track-3", "name": "Reverb", "volume": 1, "pan": 0, "muted": false, "soloed": false, "groupId": null,
                  "icon": null, "armed": false, "monitor": false, "input": {"deviceId": null, "channels": "mono"}, "takeCount": 0,
                  "kind": "bus", "instrument": null, "midiClips": [], "color": "#6c93f2", "height": 100,
                  "fx": [{"type": "reverb", "enabled": true, "params": {"size": 2, "decay": 2, "predelay": 0.02, "mix": 1}}],
                  "automation": {"volume": [], "pan": []}, "automationVisible": false, "automationParam": "volume", "automationMode": "read",
                  "sends": [], "clips": []
                }
              ]
            }
            """;
    }

    private static ProjectDocument Migrate(string json, IReadOnlyDictionary<string, MediaId>? media = null)
    {
        return ProjectMigration.FromVersion3(json, _project, _owner, new SequentialIdService(), media ?? AllBlobs());
    }

    private static Track TrackNamed(ProjectDocument document, string name)
    {
        return document.Tracks.Single(track => track.Name == name);
    }

    [Fact]
    public void ASyntheticVersion3ProjectMigratesToAValidVersion4Document()
    {
        ProjectDocument document = Migrate(SyntheticV3());

        Assert.Equal(ProjectDocument.CurrentVersion, document.Version);
        Assert.Equal(_project, document.Id);
        Assert.Equal(_owner, document.Owner);
        Assert.Equal("Synthetic song", document.Name);
        Assert.Equal(120.0, document.Bpm);
        Assert.Equal(new TimeSignature(3, 4), document.TimeSignature);
        Assert.Equal(3, document.Tracks.Count);
        Assert.Empty(ProjectValidator.Validate(document));
    }

    [Fact]
    public void TheSavedIdsAreReplacedAndTheResultRoundTripsThroughJson()
    {
        ProjectDocument document = Migrate(SyntheticV3());

        Assert.DoesNotContain(document.Tracks, track => track.Id.Value == "track-1");
        Assert.Equal(document, ProjectJson.Read(ProjectJson.Write(document)));
    }

    [Fact]
    public void TempoMarkersSectionsAndGroupsKeepTheirValues()
    {
        ProjectDocument document = Migrate(SyntheticV3());

        // The entry at time 0 is dropped, as the extension's restore drops it.
        TempoChange change = Assert.Single(document.TempoMap);
        Assert.Equal((8.0, 96.0), (change.Time, change.Bpm));
        Assert.Equal(("Chorus", 4.0), (Assert.Single(document.Markers).Name, Assert.Single(document.Markers).Time));
        Assert.Equal("Intro", Assert.Single(document.Sections).Name);
        Assert.Equal("Drums", TrackGroupName(document));
        Assert.Equal(RulerMode.Beats, document.View.Ruler);
        Assert.Equal(EditMode.Shuffle, document.View.EditMode);
        Assert.Equal("1/8", document.View.Grid);
    }

    private static string TrackGroupName(ProjectDocument document)
    {
        return Assert.Single(document.Groups).Name;
    }

    [Fact]
    public void ArmingAndMonitoringAreNeverCarriedOver()
    {
        ProjectDocument document = Migrate(SyntheticV3());

        Track vocal = TrackNamed(document, "Vocal");
        Assert.False(vocal.Armed);
        Assert.False(vocal.Monitor);
        Assert.Equal(2, vocal.TakeCount);
        Assert.Equal(vocal.Group, Assert.Single(document.Groups).Id);
    }

    [Fact]
    public void ABlobKeyBecomesTheMediaTheCallerStoredForIt()
    {
        ProjectDocument document = Migrate(SyntheticV3());

        Track vocal = TrackNamed(document, "Vocal");
        Assert.All(vocal.Clips, clip => Assert.Equal(MediaId.From("med_vocal"), clip.Media));
        Assert.Equal(MediaId.From("med_kick"), Assert.Single(document.BeatPattern.Lanes).Media);
    }

    [Fact]
    public void AClipReferenceInTheMetaPointsAtTheNewClipAndTheScoreKeepsItsFields()
    {
        ProjectDocument document = Migrate(SyntheticV3());

        Track vocal = TrackNamed(document, "Vocal");
        AudioClip first = vocal.Clips[0];
        AudioClip stem = vocal.Clips[1];
        Assert.Equal("X:1", first.Meta!.Score!.Abc);
        Assert.Equal("v1", first.Meta.Score.Label);
        Assert.Equal(first.Id, stem.Meta!.StemOf!.Value.ClipId);
        Assert.Equal("vocals", stem.Meta.StemOf!.Value.Stem);
    }

    [Fact]
    public void ASendToAMissingTrackIsDroppedAndASendToABusIsRemapped()
    {
        ProjectDocument document = Migrate(SyntheticV3());

        Track vocal = TrackNamed(document, "Vocal");
        Send send = Assert.Single(vocal.Sends);
        Assert.Equal(TrackNamed(document, "Reverb").Id, send.Bus);
        Assert.Equal(0.3, send.Level);
    }

    [Fact]
    public void EffectsBecomeTheirTypedModelWithTheSameParameters()
    {
        ProjectDocument document = Migrate(SyntheticV3());

        Track vocal = TrackNamed(document, "Vocal");
        EqEffect eq = Assert.IsType<EqEffect>(vocal.Effects[0]);
        Assert.Equal((80.0, 18000.0), (eq.HpFreq, eq.LpFreq));
        Assert.True(eq.Enabled);
        SaturationEffect saturation = Assert.IsType<SaturationEffect>(vocal.Effects[1]);
        Assert.False(saturation.Enabled);
        Assert.Equal(0.2, saturation.Drive);
        Assert.IsType<ReverbEffect>(Assert.Single(TrackNamed(document, "Reverb").Effects));
    }

    [Fact]
    public void ASynthAndItsNotesAndControllersKeepTheirValues()
    {
        ProjectDocument document = Migrate(SyntheticV3());

        Track keys = TrackNamed(document, "Keys");
        Assert.Equal(TrackKind.Instrument, keys.Kind);
        SynthInstrument synth = Assert.IsType<SynthInstrument>(keys.Instrument);
        Assert.Equal((OscillatorWave.Triangle, 3200), (synth.Osc1, (int)synth.Cutoff));
        MidiClip chords = Assert.Single(keys.MidiClips);
        Assert.Equal(new[] { 60, 64 }, chords.Notes.Select(note => note.Pitch).ToArray());
        Assert.Equal(new NoteId(3), chords.NextNoteId);
        MidiControlChange controller = Assert.Single(chords.ControlChanges);
        Assert.Equal((64, 127), (controller.Controller, controller.Value));
    }

    [Fact]
    public void AnUnknownTrackFieldIsRefusedWithItsName()
    {
        string json = SyntheticV3().Replace("\"armed\": true,", "\"armed\": true, \"flavour\": 1,");

        ProjectFormatException exception = Assert.Throws<ProjectFormatException>(() => Migrate(json));

        Assert.Contains("\"flavour\"", exception.Message);
    }

    [Fact]
    public void AVersionTwoProjectIsRefused()
    {
        string json = SyntheticV3().Replace("\"version\": 3", "\"version\": 2");

        ProjectFormatException exception = Assert.Throws<ProjectFormatException>(() => Migrate(json));

        Assert.Contains("Version 2", exception.Message);
    }

    [Fact]
    public void AVersionFourProjectIsNotMigratedAgain()
    {
        string json = SyntheticV3().Replace("\"version\": 3", "\"version\": 4");

        ProjectFormatException exception = Assert.Throws<ProjectFormatException>(() => Migrate(json));

        Assert.Contains("already version 4", exception.Message);
    }

    [Fact]
    public void AProjectWithoutAVersionIsRefused()
    {
        string json = SyntheticV3().Replace("\"version\": 3,", string.Empty);

        ProjectFormatException exception = Assert.Throws<ProjectFormatException>(() => Migrate(json));

        Assert.Contains("no version number", exception.Message);
    }

    [Fact]
    public void AClipWhoseAudioWasNeverStoredIsRefused()
    {
        IReadOnlyDictionary<string, MediaId> withoutVocal = new Dictionary<string, MediaId>
        {
            ["blob-kick"] = MediaId.From("med_kick"),
        };

        ProjectFormatException exception = Assert.Throws<ProjectFormatException>(() => Migrate(SyntheticV3(), withoutVocal));

        Assert.Contains("blob-vocal", exception.Message);
    }

    [Fact]
    public void AnEffectTheVersion4ModelDoesNotHaveIsRefused()
    {
        string json = SyntheticV3().Replace("\"type\": \"reverb\"", "\"type\": \"chorus\"");

        ProjectFormatException exception = Assert.Throws<ProjectFormatException>(() => Migrate(json));

        Assert.Contains("chorus", exception.Message);
    }

    [Fact]
    public void TwoTracksWithTheSameSavedIdAreRefused()
    {
        string json = SyntheticV3().Replace("\"id\": \"track-2\"", "\"id\": \"track-1\"");

        ProjectFormatException exception = Assert.Throws<ProjectFormatException>(() => Migrate(json));

        Assert.Contains("share the id", exception.Message);
    }

    [Fact]
    public void AnUnknownEditModeFallsBackToTheSnapSettingAsTheExtensionDoes()
    {
        ProjectDocument snapping = Migrate(SyntheticV3().Replace("\"editMode\": \"shuffle\"", "\"editMode\": \"wobble\""));
        ProjectDocument notSnapping = Migrate(SyntheticV3().Replace("\"editMode\": \"shuffle\"", "\"editMode\": \"wobble\"").Replace("\"snapEnabled\": true", "\"snapEnabled\": false"));

        Assert.Equal(EditMode.Grid, snapping.View.EditMode);
        Assert.Equal(EditMode.Slip, notSnapping.View.EditMode);
    }

    [Fact]
    public void AnEffectParameterTheVersion4ModelDoesNotHaveIsRefusedNotDropped()
    {
        string json = SyntheticV3().Replace("\"midQ\": 1,", "\"midQ\": 1, \"wobble\": 2,");

        ProjectFormatException exception = Assert.Throws<ProjectFormatException>(() => Migrate(json));

        Assert.Contains("wobble", exception.Message);
    }
}
