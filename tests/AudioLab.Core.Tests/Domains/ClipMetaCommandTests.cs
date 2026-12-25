using AudioLab.Core.Commands;
using AudioLab.Core.Model;
using AudioLab.Core.Rules;

namespace AudioLab.Core.Tests;

public sealed class ClipMetaCommandTests
{
    private readonly ClipId _a = ClipId.From("clp_a");

    private readonly ClipId _b = ClipId.From("clp_b");

    private readonly ClipId _c = ClipId.From("clp_c");

    private readonly CommandRig _rig;

    public ClipMetaCommandTests()
    {
        Track audio = BlankProject.Track("trk_1") with { Clips = [Audio("clp_a", 2), Audio("clp_b", 0), Audio("clp_c", 0)] };
        Instrument synth = InstrumentPresets.CreateSynth("Soft Keys");
        Track keys = ProjectDefaults.NewTrack(TrackId.From("trk_keys"), "Keys", TrackKind.Instrument, "#abc", synth);
        MidiClip midi = new()
        {
            Id = ClipId.From("clp_midi"),
            Name = "Midi",
            Start = 0,
            Length = 4,
            Muted = false,
            Notes = [],
            NextNoteId = new NoteId(1),
            ControlChanges = [],
        };
        _rig = new CommandRig(BlankProject.Create() with { Tracks = [audio, keys with { MidiClips = [midi] }] });
    }

    private static AudioClip Audio(string id, double offset)
    {
        return new AudioClip
        {
            Id = ClipId.From(id),
            Name = id,
            Media = MediaId.From("med_1"),
            Start = 0,
            Duration = 10,
            Offset = offset,
            TrimEnd = 0,
            Gain = 1,
            FadeIn = 0,
            FadeOut = 0,
            Muted = false,
        };
    }

    private AudioClip Clip(ClipId id) => _rig.Project.Tracks[0].Clips.First(clip => clip.Id == id);

    private SetClipScore Score(ClipId clip) => new() { Project = _rig.Id, Clip = clip, Abc = "X:1\nK:C\nCDEF|", Label = "Version A" };

    // ----- score

    [Fact]
    public void AScoreRecordIsSetFieldByFieldAndAFieldLeftOutIsRemovedOnTheNextSet()
    {
        _rig.Ok(Score(_a) with { Truncated = true, BudgetSeconds = 30.5, Seed = -5, Created = 1760000000000, Model = "m", EngineId = "e" });

        ScoreMeta score = Clip(_a).Meta!.Score!;
        Assert.Equal(("X:1\nK:C\nCDEF|", "Version A", true, 30.5, -5L), (score.Abc, score.Label, score.Truncated, score.BudgetSeconds, score.Seed));
        Assert.Equal((1760000000000L, "m", "e"), (score.Created, score.Model, score.EngineId));
        _rig.Ok(Score(_a));
        Assert.Null(Clip(_a).Meta!.Score!.Truncated);
        Assert.Null(Clip(_a).Meta!.Score!.Seed);
    }

    [Fact]
    public void ASetKeepsTheUnknownFieldsOfTheOldScoreAndTheLyricsAndStemOfTheClip()
    {
        using System.Text.Json.JsonDocument future = System.Text.Json.JsonDocument.Parse("""{"x":1}""");
        ScoreMeta old = new() { Label = "Old", Extra = ExtraFields.FromJson(("futureField", future.RootElement.GetRawText())) };
        AudioClip clip = Audio("clp_a", 0) with { Meta = new ClipMeta { Score = old, StemOf = new StemOf(_b, "drums") } };
        CommandRig rig = new(BlankProject.Create() with { Tracks = [BlankProject.Track("trk_1") with { Clips = [clip, Audio("clp_b", 0)] }] });

        rig.Ok(new SetClipScore { Project = rig.Id, Clip = _a, Label = "New" });

        ClipMeta meta = rig.Project.Tracks[0].Clips[0].Meta!;
        Assert.Equal("New", meta.Score!.Label);
        Assert.Equal(old.Extra, meta.Score.Extra);
        Assert.Equal(new StemOf(_b, "drums"), meta.StemOf);
    }

    [Fact]
    public void AScoreWithAnOutOfRangeFieldOrAClipThatIsNotAnAudioClipIsRefusedWithTheRightClass()
    {
        SetClipScore good = Score(_a);

        _rig.RefusedWith(good with { BudgetSeconds = -1 }, CommandErrorCode.Invalid);
        _rig.RefusedWith(good with { BudgetSeconds = double.NaN }, CommandErrorCode.Invalid);
        _rig.RefusedWith(good with { Created = -1 }, CommandErrorCode.Invalid);
        _rig.RefusedWith(good with { Label = new string('l', 201) }, CommandErrorCode.Invalid);
        _rig.RefusedWith(good with { Model = new string('m', 129) }, CommandErrorCode.Invalid);
        _rig.RefusedWith(good with { Abc = new string('a', 1_000_001) }, CommandErrorCode.Invalid);
        _rig.RefusedWith(good with { Abc = "X:1\u0007" }, CommandErrorCode.Invalid);
        _rig.RefusedWith(good with { Clip = ClipId.From("clp_none"), BudgetSeconds = -1 }, CommandErrorCode.NotFound);
        _rig.RefusedWith(good with { Clip = ClipId.From("clp_midi") }, CommandErrorCode.Rejected);
    }

    [Fact]
    public void AParentMustBeAnotherAudioClipOfTheProjectAndMayNotMakeALoop()
    {
        _rig.Ok(Score(_b) with { Parent = _a });
        _rig.Ok(Score(_c) with { Parent = _b });

        _rig.RefusedWith(Score(_a) with { Parent = _a }, CommandErrorCode.Rejected);
        _rig.RefusedWith(Score(_a) with { Parent = _c }, CommandErrorCode.Rejected);
        _rig.RefusedWith(Score(_a) with { Parent = ClipId.From("clp_none") }, CommandErrorCode.NotFound);
        _rig.RefusedWith(Score(_a) with { Parent = ClipId.From("clp_none"), BudgetSeconds = -1 }, CommandErrorCode.Invalid);
        _rig.RefusedWith(Score(_a) with { Parent = ClipId.From("clp_midi") }, CommandErrorCode.Rejected);
        _rig.Ok(Score(_a) with { Parent = null });
        Assert.Equal(_b, Clip(_c).Meta!.Score!.Parent);
    }

    [Fact]
    public void ALabelIsSetOnAClipThatHasAScoreAndRefusedOnOneThatHasNone()
    {
        _rig.RefusedWith(new SetScoreLabel { Project = _rig.Id, Clip = _a, Label = "x" }, CommandErrorCode.Rejected);
        _rig.Ok(Score(_a));

        _rig.Ok(new SetScoreLabel { Project = _rig.Id, Clip = _a, Label = "Take two" });
        Assert.Equal("Take two", Clip(_a).Meta!.Score!.Label);
        _rig.Ok(new SetScoreLabel { Project = _rig.Id, Clip = _a });

        Assert.Null(Clip(_a).Meta!.Score!.Label);
        Assert.Equal("X:1\nK:C\nCDEF|", Clip(_a).Meta!.Score!.Abc);
        _rig.RefusedWith(new SetScoreLabel { Project = _rig.Id, Clip = _a, Label = new string('l', 201) }, CommandErrorCode.Invalid);
        _rig.RefusedWith(new SetScoreLabel { Project = _rig.Id, Clip = ClipId.From("clp_none"), Label = "x" }, CommandErrorCode.NotFound);
    }

    [Fact]
    public void ClearingAScoreLeavesTheOtherMetadataAndAClipWithNoMetaIsLeftAlone()
    {
        int steps = _rig.History.UndoCount;
        Assert.True(_rig.Run(new ClearClipScore { Project = _rig.Id, Clip = _a }).Succeeded);
        Assert.Equal(steps, _rig.History.UndoCount);
        _rig.Ok(Score(_a));
        _rig.Ok(new SetClipStem { Project = _rig.Id, Clip = _a, Source = _b, Stem = "drums" });

        _rig.Ok(new ClearClipScore { Project = _rig.Id, Clip = _a });

        Assert.Null(Clip(_a).Meta!.Score);
        Assert.NotNull(Clip(_a).Meta!.StemOf);
        _rig.Ok(new ClearClipStem { Project = _rig.Id, Clip = _a });
        Assert.Null(Clip(_a).Meta);
    }

    // ----- stem

    private AddStemTracks Karaoke() => new()
    {
        Project = _rig.Id,
        Clip = _a,
        Original = Clip(_a).Media,
        Offset = 2,
        Length = 8,
        Outputs = [new StemOutput("vocals", MediaId.From("med_voice")), new StemOutput("instrumental", MediaId.From("med_music"))],
    };

    [Fact]
    public void KaraokePlacesBothTracksLinksLyricsAndMutesOneClipInOneUndoStep()
    {
        _rig.Ok(new ApplyLyricsAlignment
        {
            Project = _rig.Id,
            Clip = _a,
            Text = "la la",
            Words = [new HeardWord("la", 0.5, 1), new HeardWord("la", 1, 2)],
        });
        ProjectDocument before = _rig.Project;
        int steps = _rig.History.UndoCount;
        AddStemTracks add = Karaoke();
        IReadOnlyList<string> ids = _rig.Created(add);
        ProjectDocument after = _rig.Project;
        Assert.Equal(steps + 1, _rig.History.UndoCount);
        Assert.True(Clip(_a).Muted);
        Assert.False(Clip(_b).Muted);
        AudioClip vocals = Assert.Single(after.Tracks[2].Clips);
        AudioClip music = Assert.Single(after.Tracks[3].Clips);
        Assert.Equal([after.Tracks[2].Id.Value, vocals.Id.Value, after.Tracks[3].Id.Value, music.Id.Value], ids);
        Assert.Equal(new StemOf(_a, "vocals", 2), vocals.Meta!.StemOf);
        Assert.Equal([0.5, 1.0], vocals.Meta.Lyrics!.Words.Select(word => word.Start));
        Assert.Equal(new StemOf(_a, "instrumental", 2), music.Meta!.StemOf);
        Assert.Null(music.Meta.Lyrics);
        Assert.Equal((Clip(_a).Start, 8.0, 0.0, add.Outputs[0].Media), (vocals.Start, vocals.Duration, vocals.Offset, vocals.Media));
        Assert.Equal("Vocals: clp_a", after.Tracks[2].Name);
        _rig.History.Undo();
        Assert.Equal(before, _rig.Project);
        _rig.History.Redo();
        Assert.Equal(after, _rig.Project);
    }

    [Fact]
    public void TwelveStemsKeepTheSourceOrderAndUndoAsOneEdit()
    {
        string[] names = ["drums", "bass", "vocals", "piano", "ac_guitar", "e_guitar", "wind", "pitched_perc", "keys", "sitar", "sfx", "strings"];
        StemOutput[] outputs = [.. names.Select((name, index) => new StemOutput(name, MediaId.From($"med_stem{index}")))];
        ProjectDocument before = _rig.Project;
        AddStemTracks add = Karaoke() with { Outputs = outputs };
        _rig.Refused(add with { Outputs = [.. outputs, new StemOutput("other", MediaId.From("med_extra"))] });
        Assert.Equal(24, _rig.Created(add).Count);
        Assert.True(Clip(_a).Muted);
        Track[] tracks = [.. _rig.Project.Tracks.Skip(before.Tracks.Count)];
        Assert.Equal(names.Length, tracks.Length);
        for (int i = 0; i < names.Length; i++)
        {
            AudioClip part = Assert.Single(tracks[i].Clips);
            Assert.Equal(outputs[i].Media, part.Media);
            Assert.Equal(new StemOf(_a, names[i], 2), part.Meta!.StemOf);
        }
        _rig.History.Undo();
        Assert.Equal(before, _rig.Project);
    }

    [Fact]
    public void StaleOrOverlappingOutputsDoNotMuteTheSource()
    {
        AddStemTracks add = Karaoke();
        _rig.Refused(add with { Offset = 0 });
        _rig.Refused(add with { Length = 7 });
        _rig.Refused(add with { Original = MediaId.From("med_replaced") });
        _rig.Refused(add with { Outputs = [] });
        _rig.Refused(add with { Outputs = [add.Outputs[0], add.Outputs[1] with { Stem = "vocals" }] });
        _rig.Refused(add with { Outputs = [add.Outputs[0] with { Stem = "drums" }, add.Outputs[1]] });
        _rig.Refused(add with { Outputs = [add.Outputs[0] with { Media = add.Original }] });
        _rig.Refused(add with { Outputs = [add.Outputs[0] with { Stem = "unknown" }] });
        Assert.False(Clip(_a).Muted);
    }

    [Fact]
    public void AStemRecordsItsSourceAndAVocalStemTakesTheSourcesLyricsRebasedToStartAtZero()
    {
        _rig.Ok(new ApplyLyricsAlignment
        {
            Project = _rig.Id,
            Clip = _a,
            Text = "la la",
            Words = [new HeardWord("la", 0.5, 1), new HeardWord("la", 1, 2)],
        });
        Assert.Equal([2.5, 3.0], Clip(_a).Meta!.Lyrics!.Words.Select(word => word.Start));

        _rig.Ok(new SetClipStem { Project = _rig.Id, Clip = _b, Source = _a, Stem = "Vocals" });
        _rig.Ok(new SetClipStem { Project = _rig.Id, Clip = _c, Source = _a, Stem = "drums" });

        Assert.Equal(new StemOf(_a, "Vocals", 2), Clip(_b).Meta!.StemOf);
        Assert.Equal([0.5, 1.0], Clip(_b).Meta!.Lyrics!.Words.Select(word => word.Start));
        Assert.Null(Clip(_c).Meta!.Lyrics);
    }

    [Fact]
    public void AStemOfASourceWithNoLyricsKeepsItsOwn()
    {
        _rig.Ok(new SetLyricsText { Project = _rig.Id, Clip = _b, Text = "own words" });

        _rig.Ok(new SetClipStem { Project = _rig.Id, Clip = _b, Source = _a, Stem = "vocals" });

        Assert.Equal("own words", Clip(_b).Meta!.Lyrics!.Text);
    }

    [Fact]
    public void AStemNeedsAnotherAudioClipAsItsSourceAndANameThatIsNotBlankOrTooLong()
    {
        SetClipStem stem = new() { Project = _rig.Id, Clip = _b, Source = _a, Stem = "bass" };

        _rig.RefusedWith(stem with { Source = _b }, CommandErrorCode.Rejected);
        _rig.RefusedWith(stem with { Stem = "  " }, CommandErrorCode.Rejected);
        _rig.RefusedWith(stem with { Stem = new string('s', 129) }, CommandErrorCode.Invalid);
        Assert.Contains("128", _rig.Refused(stem with { Stem = new string('s', 250) }).Errors[0].Message);
        _rig.RefusedWith(stem with { SourceOffset = -1 }, CommandErrorCode.Invalid);
        _rig.RefusedWith(stem with { SourceOffset = 11 }, CommandErrorCode.Invalid);
        _rig.RefusedWith(stem with { SourceOffset = double.NaN }, CommandErrorCode.Invalid);
        _rig.RefusedWith(stem with { Source = ClipId.From("clp_none"), Stem = " " }, CommandErrorCode.NotFound);
        _rig.RefusedWith(stem with { Source = ClipId.From("clp_midi") }, CommandErrorCode.Rejected);
        _rig.RefusedWith(stem with { Clip = ClipId.From("clp_none"), Source = ClipId.From("clp_none2") }, CommandErrorCode.NotFound);
        _rig.RefusedWith(stem with { Clip = ClipId.From("clp_midi") }, CommandErrorCode.Rejected);
        _rig.Ok(stem);
        Assert.Equal(new StemOf(_a, "bass", 2), Clip(_b).Meta!.StemOf);
    }

    [Fact]
    public void AStemRecordsTheOffsetItWasCutAtAndALaterTrimOfTheSourceDoesNotMoveItsLyrics()
    {
        _rig.Ok(new ApplyLyricsAlignment { Project = _rig.Id, Clip = _a, Text = "la", Words = [new HeardWord("la", 0.5, 1)] });
        _rig.Ok(new SetClipStem { Project = _rig.Id, Clip = _b, Source = _a, Stem = "vocals" });
        Assert.Equal(0.5, Clip(_b).Meta!.Lyrics!.Words[0].Start);

        _rig.Ok(new TrimClip { Project = _rig.Id, Clip = _a, Edge = ClipEdge.Start, Time = 1 });
        Assert.Equal(3.0, Clip(_a).Offset);
        _rig.Ok(new ShiftLyrics { Project = _rig.Id, Clip = _a, Seconds = 0.5 });

        // Source seconds 3.0 less the offset of 2 the stem was cut at, not less the clip's offset of 3 now.
        Assert.Equal(3.0, Clip(_a).Meta!.Lyrics!.Words[0].Start);
        Assert.Equal(1.0, Clip(_b).Meta!.Lyrics!.Words[0].Start);
        Assert.Equal(2.0, Clip(_b).Meta!.StemOf!.Value.SourceOffset);
    }

    [Fact]
    public void ACutOffsetThatIsGivenIsRecordedAndUsedInPlaceOfTheSourcesOffset()
    {
        _rig.Ok(new ApplyLyricsAlignment { Project = _rig.Id, Clip = _a, Text = "la", Words = [new HeardWord("la", 0.5, 1)] });

        _rig.Ok(new SetClipStem { Project = _rig.Id, Clip = _b, Source = _a, Stem = "vocals", SourceOffset = 1 });

        Assert.Equal(1.0, Clip(_b).Meta!.StemOf!.Value.SourceOffset);
        Assert.Equal(1.5, Clip(_b).Meta!.Lyrics!.Words[0].Start);
    }

    [Fact]
    public void StemsThatWouldPointAtEachOtherAreRefused()
    {
        _rig.Ok(new SetClipStem { Project = _rig.Id, Clip = _b, Source = _a, Stem = "bass" });
        _rig.Ok(new SetClipStem { Project = _rig.Id, Clip = _c, Source = _b, Stem = "bass" });

        _rig.RefusedWith(new SetClipStem { Project = _rig.Id, Clip = _a, Source = _b, Stem = "bass" }, CommandErrorCode.Rejected);
        _rig.RefusedWith(new SetClipStem { Project = _rig.Id, Clip = _a, Source = _c, Stem = "bass" }, CommandErrorCode.Rejected);
        _rig.Ok(new SetClipStem { Project = _rig.Id, Clip = _c, Source = _a, Stem = "bass" });
    }

    [Fact]
    public void DeletingTheSourceOfAStemClearsItsLinkAsTheClipCommandsAlreadyDo()
    {
        _rig.Ok(new SetClipStem { Project = _rig.Id, Clip = _b, Source = _a, Stem = "bass" });
        _rig.Ok(Score(_c) with { Parent = _a });

        _rig.Ok(new DeleteClip { Project = _rig.Id, Clip = _a });

        Assert.Null(Clip(_b).Meta!.StemOf!.Value.ClipId);
        Assert.Null(Clip(_c).Meta!.Score!.Parent);
    }
}
