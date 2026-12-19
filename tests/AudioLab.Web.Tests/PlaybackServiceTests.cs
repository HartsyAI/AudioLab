using AudioLab.Core.Commands;
using AudioLab.Core.Model;
using AudioLab.Core.Playback;
using AudioLab.Core.Realtime;
using AudioLab.Web.Interop;
using AudioLab.Web.Services;

namespace AudioLab.Web.Tests;

/// <summary>Holds the tests of the page's playback service.</summary>
public sealed class PlaybackServiceTests
{
    private readonly FakeAudioHost _host = new();
    private readonly FakeProjectHub _hub = new();

    private PlaybackService Service() =>
        new(_host, new HttpClient { BaseAddress = new Uri("http://example.test/audiolab/") }, TimeProvider.System);

    private static BeatLane Pad => new()
    {
        Id = BeatLaneId.From("pad"),
        Media = MediaId.From("kick"),
        Name = "Kick",
        Gain = 0.4,
        Steps = [true, false],
    };

    /// <summary>Play applies after a preview starts the engine, unless a later Pause or Stop replaces the request.</summary>
    [Theory]
    [InlineData("play", true)]
    [InlineData("pause", false)]
    [InlineData("stop", false)]
    [InlineData("close preview", true)]
    public async Task ATransportRequestDuringPreviewStartupIsAppliedOnce(string last, bool play)
    {
        using PlaybackService playback = Service();
        _host.StartGate = new TaskCompletionSource();
        Task preview = playback.AuditionBeatAsync(Song.Empty(), Pad);
        await playback.PlayAsync();
        if (last == "pause")
        {
            playback.Pause();
        }
        if (last == "stop")
        {
            playback.Stop();
        }
        if (last == "close preview")
        {
            playback.StopBeat();
        }
        _host.StartGate.SetResult();
        await preview;
        Assert.Equal(play ? 1 : 0, _host.Calls.Count(call => call == "play"));
        Assert.Equal(last is "stop" or "close preview" ? 0 : 1, _host.Previews.Count);
    }

    /// <summary>Preview locks to the playhead tempo and excludes arrangement tracks. Stop still ends the preview.</summary>
    [Fact]
    public async Task LoopPreviewKeepsThePlayheadAndStartsNoTransport()
    {
        ProjectDocument project = Song.Empty(changes: [new TempoChange(TempoChangeId.From("change"), 2, 138)]) with
        {
            Tracks = [Song.NewTrack("voice")],
            BeatPattern = new BeatPattern { Steps = 2, Swing = 0.3, Lanes = [Pad] },
        };
        using PlaybackService playback = Service();
        playback.Seek(5);
        await playback.AuditionBeatAsync(project);
        Assert.True(playback.PreviewLoop);
        (string json, bool loop) = Assert.Single(_host.Previews);
        Assert.True(loop);
        ProjectDocument preview = ProjectJson.Read(json);
        Assert.Equal(138, preview.Bpm);
        Assert.Empty(preview.Tracks);
        Assert.Equal(project.BeatPattern, preview.BeatPattern);
        Assert.DoesNotContain("play", _host.Calls);
        Assert.Equal(5, playback.Position);
        playback.Stop();
        Assert.False(playback.PreviewLoop);
        Assert.Contains("stop beat", _host.Calls);
    }

    /// <summary>Failures are visible after a transport update, with a retry that clears the reason.</summary>
    [Fact]
    public async Task PreviewFailuresHaveTheirOwnStatusUntilTheNextAttempt()
    {
        using PlaybackService playback = Service();
        _host.PreviewFailure = new AudioHostException("missing sample");
        await playback.AuditionBeatAsync(Song.Empty(), Pad);
        _host.Report(Status());
        Assert.NotNull(playback.PreviewProblem);
        Assert.False(playback.PreviewLoop);
        _host.PreviewFailure = null;
        await playback.AuditionBeatAsync(Song.Empty(), Pad);
        Assert.Null(playback.PreviewProblem);
    }

    /// <summary>A single pad plays the raw sample, including before any steps have been programmed.</summary>
    [Fact]
    public async Task AOneShotUsesOneHitAtUnityAndDoesNotChangeThePattern()
    {
        BeatLane pad = Pad with { Steps = [false, false], Gain = 0 };
        ProjectDocument project = Song.Empty() with { BeatPattern = new BeatPattern { Steps = 2, Swing = 0, Lanes = [pad] } };
        using PlaybackService playback = Service();
        await playback.AuditionBeatAsync(project, pad);
        (string json, bool loop) = Assert.Single(_host.Previews);
        Assert.False(loop);
        BeatLane heard = Assert.Single(ProjectJson.Read(json).BeatPattern.Lanes);
        Assert.Equal(1, heard.Gain);
        Assert.True(Assert.Single(heard.Steps));
        Assert.Equal(pad, Assert.Single(project.BeatPattern.Lanes));
    }

    /// <summary>Closing the tab while the worker starts cancels the request even before the first sample fetch.</summary>
    [Fact]
    public async Task AStopWhileStartingSuppressesThePendingPreview()
    {
        _host.StartGate = new TaskCompletionSource();
        using PlaybackService playback = Service();
        List<PlaybackPhase> seen = [];
        playback.PreviewChanged += () => seen.Add(playback.Phase);
        Task pending = playback.AuditionBeatAsync(Song.Empty(), Pad);
        playback.StopBeat();
        _host.StartGate.SetResult();
        await pending;
        Assert.Empty(_host.Previews);
        Assert.Equal(PlaybackPhase.Ready, seen[^1]);
        Assert.False(playback.PreviewLoop);
    }

    private async Task<LiveProject> OpenAsync()
    {
        LiveProject live = new(new FakeHubFactory(_hub), new CommandSender(CoreCommands.CreateRegistry()));
        await live.OpenAsync("song");
        return live;
    }

    private static HostStatus Status(TransportState state = TransportState.Stopped, long position = 0) =>
        new(state, position, 48000, 1, 0, null, 10, 0, 0.5, 0, default, []);

    private static ProjectChange Change(long revision, ProjectDocument document) =>
        new("song", revision, ProjectJson.Write(document), "track_add");

    /// <summary>The latest key wins during startup. Releasing the earlier key again cannot stop its replacement.</summary>
    [Fact]
    public async Task OnlyTheLastHeldKeyIsSentWhenTheWorkerStarts()
    {
        using PlaybackService service = Service();
        await using LiveProject live = await OpenAsync();
        service.Follow(live);
        Track keys = Song.WithMidi("keys");
        _hub.Push(Change(5, Song.Empty().With(keys)));
        _host.StartGate = new TaskCompletionSource();
        Task first = service.NoteOnAsync(keys.Id, 60, 70);
        await service.NoteOffAsync(keys.Id, 60);
        Task second = service.NoteOnAsync(keys.Id, 64, 90);
        _host.StartGate.SetResult();
        await Task.WhenAll(first, second);
        await service.NoteOffAsync(keys.Id, 60);
        Assert.Equal(["start http://example.test/audiolab/ 100", "seek 0", "on keys 64 90"], _host.Calls);
        service.Stop();
        Assert.Equal(["off", "stop"], _host.Calls.TakeLast(2));
        Assert.Equal(TransportState.Stopped, service.Transport);
    }

    /// <summary>An empty sampler has an actionable explanation and does not launch the worker.</summary>
    [Fact]
    public async Task AnUnassignedSamplerCannotStartANote()
    {
        using PlaybackService service = Service();
        await using LiveProject live = await OpenAsync();
        service.Follow(live);
        Track keys = Song.WithMidi("keys") with { Instrument = InstrumentPresets.CreateSampler() };
        _hub.Push(Change(5, Song.Empty().With(keys)));
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.NoteOnAsync(keys.Id, 60, 90));
        Assert.Contains("assign a sample", error.Message, StringComparison.Ordinal);
        Assert.Empty(_host.Calls);
    }

    /// <summary>The engine starts on the play that asks for it and not before.</summary>
    [Fact]
    public async Task TheEngineStartsOnThePlayThatAsksForItAndNotBefore()
    {
        using PlaybackService playback = Service();
        playback.Seek(2.5);
        playback.SetLoop(true);
        Assert.Empty(_host.Calls);

        await playback.PlayAsync();

        Assert.Equal(PlaybackPhase.Ready, playback.Phase);
        Assert.Equal(["start http://example.test/audiolab/ 100", "seek 2.5", "play"], _host.Calls);
    }

    /// <summary>An engine that cannot start is reported and play does nothing.</summary>
    [Fact]
    public async Task AnEngineThatCannotStartIsReportedAndPlayDoesNothing()
    {
        _host.StartFailure = new AudioHostException("No audio worklet.");
        using PlaybackService playback = Service();

        await playback.PlayAsync();

        Assert.Equal(PlaybackPhase.Failed, playback.Phase);
        Assert.Equal("No audio worklet.", playback.Problem);
        Assert.DoesNotContain("play", _host.Calls);
    }

    /// <summary>The open project goes to the engine on start and on every new revision.</summary>
    [Fact]
    public async Task TheOpenProjectGoesToTheEngineOnStartAndOnEveryNewRevision()
    {
        await using LiveProject live = await OpenAsync();
        using PlaybackService playback = Service();
        playback.Follow(live);
        Assert.Empty(_host.Documents);

        await playback.PlayAsync();
        _hub.Push(Change(5, Song.Empty() with { Name = "Five" }));
        _hub.Push(Change(5, Song.Empty() with { Name = "Again" }));
        _hub.Push(Change(6, Song.Empty() with { Name = "Six" }));

        Assert.Equal([1, 2, 3], _host.Documents.Select(sent => sent.Revision));
        Assert.Contains("Six", _host.Documents[^1].Json);
    }

    /// <summary>Leaving the project lets the engine go because its plan and its clips belonged to the project.</summary>
    [Fact]
    public async Task LeavingTheProjectLetsTheEngineGoAndTheNextPlayStartsItAgain()
    {
        await using LiveProject live = await OpenAsync();
        using PlaybackService playback = Service();
        playback.Follow(live);
        await playback.PlayAsync();
        _host.Report(Status(TransportState.Playing, 1) with { Master = new LevelPair(0.5, 0.5) });

        playback.Unfollow();

        Assert.Equal("dispose", _host.Calls[^1]);
        Assert.Equal(PlaybackPhase.Idle, playback.Phase);
        Assert.Equal(default, playback.Master);
        await playback.PlayAsync();
        Assert.Equal(PlaybackPhase.Ready, playback.Phase);
    }

    /// <summary>The loop covers what is heard and its end follows an edit.</summary>
    [Fact]
    public async Task TheLoopCoversWhatIsHeardAndItsEndFollowsAnEdit()
    {
        ProjectDocument empty = Song.Empty();
        _hub.JoinDocument = ProjectJson.Write(empty.With(Song.NewTrack("t1", 64, Song.Audio("c1", 0, 4))));
        await using LiveProject live = await OpenAsync();
        using PlaybackService playback = Service();
        playback.Follow(live);
        await playback.PlayAsync();

        playback.SetLoop(true);
        Assert.Equal((0, 4), playback.LoopRange);
        _hub.Push(Change(2, empty.With(Song.NewTrack("t1", 64, Song.Audio("c1", 0, 9)))));

        Assert.Equal((0, 9), playback.LoopRange);
        Assert.Equal("loop True 0 9", _host.Calls[^1]);
        playback.SetLoop(false);
        Assert.Null(playback.LoopRange);
        Assert.Equal("loop False 0 0", _host.Calls[^1]);
    }

    /// <summary>The worklet keeps consuming chunks during a preview. Its offset into a stationary chunk is not transport time.</summary>
    [Theory]
    [InlineData(TransportState.Stopped)]
    [InlineData(TransportState.Paused)]
    public async Task APreviewDoesNotAdvanceAStationaryPlayhead(TransportState state)
    {
        using PlaybackService playback = Service();
        playback.Seek(4.25);
        await playback.AuditionBeatAsync(Song.Empty(), Pad);
        _host.Report(Status(state, 204000));
        _host.Report(new WorkletStats(204384, 2048, 2000, 0, 0, true, 0));
        Assert.Equal(4.25, playback.Position);
        playback.Seek(8.5);
        Assert.Equal(8.5, playback.Position);
        _host.Report(Status(state, 408000));
        _host.Report(new WorkletStats(408128, 2048, 2000, 0, 0, true, 512));
        Assert.Equal(8.5, playback.Position);
    }

    /// <summary>The transport position and levels come from what the engine reports.</summary>
    [Fact]
    public async Task TheTransportPositionAndLevelsComeFromWhatTheEngineReports()
    {
        using PlaybackService playback = Service();
        await playback.PlayAsync();

        _host.Report(Status(TransportState.Playing, 96000));
        _host.Report(new WorkletStats(72000, 2048, 2000, 0, 0, true, 0));
        Assert.Equal(TransportState.Playing, playback.Transport);
        Assert.Equal(1.5, playback.Position);

        _host.Report(Status() with { Master = new LevelPair(0.5, 0.25), Tracks = [new TrackLevel("t1", new LevelPair(0.8, 0.8))] });
        Assert.Equal(new LevelPair(0.5, 0.25), playback.Master);
        Assert.Equal(new LevelPair(0.8, 0.8), playback.LevelOf(TrackId.From("t1")));

        _host.Report(Status());
        Assert.True(playback.Master.Left < 0.5 && playback.Master.Left > 0);
    }

    /// <summary>A worker that crashes after it started ends the engine, says why, and the next Play starts it again.</summary>
    [Fact]
    public async Task AWorkerThatCrashesAfterItStartedEndsTheEngineAndTheNextPlayStartsItAgain()
    {
        using PlaybackService playback = Service();
        await playback.PlayAsync();

        _host.Fail("The engine's worker failed: out of memory.");

        Assert.Equal(PlaybackPhase.Failed, playback.Phase);
        Assert.Contains("out of memory", playback.Problem);
        Assert.Contains("Press Play", playback.Problem);
        await playback.PlayAsync();
        Assert.Equal(PlaybackPhase.Ready, playback.Phase);
        Assert.Null(playback.Problem);
    }

    /// <summary>A call the worker refuses shows its reason and leaves the engine and the transport as they were.</summary>
    [Fact]
    public async Task ACallTheWorkerRefusesShowsItsReasonAndPauseAndStopStillReachTheEngine()
    {
        using PlaybackService playback = Service();
        await playback.PlayAsync();

        _host.Reject("Something the worker did not like.");
        playback.Pause();
        playback.Stop();

        Assert.Equal(PlaybackPhase.Ready, playback.Phase);
        Assert.Equal("Something the worker did not like.", playback.Problem);
        Assert.Equal(["pause", "stop"], _host.Calls.TakeLast(2));
    }

    /// <summary>A start that times out leaves the service failed with the reason, not starting for ever.</summary>
    [Fact]
    public async Task AStartThatTimesOutIsAFailureWithTheReasonAndNotAServiceStuckStarting()
    {
        _host.StartFailure = new TimeoutException("The worker did not start.");
        using PlaybackService playback = Service();

        await playback.PlayAsync();

        Assert.Equal(PlaybackPhase.Failed, playback.Phase);
        Assert.Contains("did not start", playback.Problem);
    }

    /// <summary>A press made while the engine is starting is asked too: a second press pauses, so the start that ends later does not play.</summary>
    [Fact]
    public async Task APressWhileTheEngineStartsIsAskedAndAPauseBeforeTheStartEndsKeepsItSilent()
    {
        _host.StartGate = new TaskCompletionSource();
        using PlaybackService playback = Service();

        Task first = playback.TogglePlayAsync();
        await playback.TogglePlayAsync();
        _host.StartGate.SetResult();
        await first;

        Assert.Equal(PlaybackPhase.Ready, playback.Phase);
        Assert.DoesNotContain("play", _host.Calls);
    }

    /// <summary>A play pressed while the engine starts plays when the start ends, as the press asked.</summary>
    [Fact]
    public async Task APlayPressedWhileTheEngineStartsPlaysWhenTheStartEnds()
    {
        _host.StartGate = new TaskCompletionSource();
        using PlaybackService playback = Service();

        Task first = playback.TogglePlayAsync();
        _host.StartGate.SetResult();
        await first;

        Assert.Equal(PlaybackPhase.Ready, playback.Phase);
        Assert.Contains("play", _host.Calls);
    }

    /// <summary>A ring that has not filled is said so, so a zero dropout count before the first fill is not read as a pass.</summary>
    [Fact]
    public async Task ARingThatHasNotFilledIsSaidSoAndTheCountIsNotYetAPass()
    {
        using PlaybackService playback = Service();
        await playback.PlayAsync();

        _host.Report(new WorkletStats(0, 0, 0, 0, 0, false, 0));
        Assert.False(playback.Primed);
        Assert.Equal(0, playback.Dropouts);

        _host.Report(new WorkletStats(0, 2048, 2048, 0, 0, true, 0));
        Assert.True(playback.Primed);
    }

    /// <summary>Play, pause and play again while the engine starts are one play when the start ends, not two and not none.</summary>
    [Fact]
    public async Task PlayPauseAndPlayWhileTheEngineStartsSendExactlyOnePlay()
    {
        _host.StartGate = new TaskCompletionSource();
        using PlaybackService playback = Service();

        Task first = playback.TogglePlayAsync();
        await playback.TogglePlayAsync();
        await playback.TogglePlayAsync();
        _host.StartGate.SetResult();
        await first;

        Assert.Equal(PlaybackPhase.Ready, playback.Phase);
        Assert.Single(_host.Calls, call => call == "play");
        Assert.Single(_host.Calls, call => call.StartsWith("start", StringComparison.Ordinal));
    }

    /// <summary>A start that ends after the project was left does not bring the engine back: it is let go and nothing is sent to it.</summary>
    [Fact]
    public async Task AStartThatEndsAfterTheProjectWasLeftLetsTheEngineGoAndSendsItNothing()
    {
        await using LiveProject live = await OpenAsync();
        _host.StartGate = new TaskCompletionSource();
        using PlaybackService playback = Service();
        playback.Follow(live);

        Task start = playback.PlayAsync();
        playback.Unfollow();
        _host.StartGate.SetResult();
        await start;

        Assert.Equal(PlaybackPhase.Idle, playback.Phase);
        Assert.Null(playback.Problem);
        Assert.False(_host.Running);
        Assert.Empty(_host.Documents);
        Assert.DoesNotContain(_host.Calls, call => call == "play" || call.StartsWith("seek", StringComparison.Ordinal));
        Assert.Equal("dispose", _host.Calls[^1]);
    }

    /// <summary>A chunk the ring had no room for is counted and said, and the count starts again with the engine.</summary>
    [Fact]
    public async Task AnOverflowOfTheRingIsCountedAndTheCountStartsAgainWithTheEngine()
    {
        using PlaybackService playback = Service();
        await playback.PlayAsync();

        _host.Report(new WorkletStats(0, 2048, 2048, 0, 0, true, 0, Overflows: 2));
        Assert.Equal(2, playback.Overflows);
        Assert.Equal(0, playback.Dropouts);

        _host.Fail("The worker stopped.");
        Assert.Equal(0, playback.Overflows);
    }

    /// <summary>The toggle goes by what was last asked, so a quick second press pauses and does not send play twice.</summary>
    [Fact]
    public async Task ThePlayToggleGoesByWhatWasLastAskedNotByTheLastReport()
    {
        using PlaybackService playback = Service();

        await playback.TogglePlayAsync();
        await playback.TogglePlayAsync();
        await playback.TogglePlayAsync();

        Assert.Equal(["play", "pause", "play"], _host.Calls.Where(call => call is "play" or "pause"));
    }

    /// <summary>A track the engine stops reporting falls to nothing and a closed project leaves no levels behind.</summary>
    [Fact]
    public async Task ATrackTheEngineStopsReportingFallsToNothing()
    {
        using PlaybackService playback = Service();
        await playback.PlayAsync();
        _host.Report(Status() with { Tracks = [new TrackLevel("t1", new LevelPair(0.8, 0.8))] });

        for (int i = 0; i < 80; i++)
        {
            _host.Report(Status());
        }

        Assert.Equal(default, playback.LevelOf(TrackId.From("t1")));
    }
}
