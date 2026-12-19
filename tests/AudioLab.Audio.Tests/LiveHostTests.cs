using System.Buffers.Binary;
using System.Text.Json;
using AudioLab.Audio.Live;
using AudioLab.Audio.Tests.Support;
using AudioLab.Audio.Wav;
using AudioLab.Core.Model;
using AudioLab.Core.Playback;

namespace AudioLab.Audio.Tests;

public sealed class LiveHostTests
{
    private const int Rate = 8000;
    private const int Chunk = 128;

    private sealed class FakeClips : IClipSource
    {
        public Dictionary<MediaId, PcmAudio> Audio { get; } = [];

        public List<MediaId> Fetched { get; } = [];

        public TaskCompletionSource? Gate { get; set; }

        public Exception? Failure { get; set; }

        public async Task<PcmAudio> LoadAsync(MediaId id, Func<CancellationToken, Task> pause, CancellationToken cancellationToken)
        {
            Fetched.Add(id);
            if (Gate is not null)
            {
                await Gate.Task;
            }
            return Failure is not null ? throw Failure : Audio[id];
        }
    }

    private static ProjectDocument Document(string name, params (string Track, string Media, bool Muted)[] clips)
    {
        Track[] tracks =
        [
            .. clips.Select(clip => TestProject.Track(clip.Track, TrackKind.Audio, TestProject.Clip($"c-{clip.Track}", clip.Media, 0, 2)) with
            {
                Muted = clip.Muted,
            }),
        ];
        return TestProject.Create(tracks) with { Name = name };
    }

    private static LiveHost HostOf(FakeClips clips) => new(clips, Rate, Chunk, _ => Task.CompletedTask);

    private static Task Send(LiveHost host, ProjectDocument document, long revision) =>
        host.SetDocumentAsync(ProjectJson.Write(document), revision);

    private static HostStatus Status(LiveHost host) =>
        JsonSerializer.Deserialize(host.ReadStatus(), PlaybackJsonContext.Default.HostStatus)!;

    private static FakeClips Clips(params string[] ids)
    {
        FakeClips clips = new();
        foreach (string id in ids)
        {
            clips.Audio[MediaId.From(id)] = Signals.Constant(0.5f, 2, Rate);
        }
        return clips;
    }

    private static ProjectDocument Keys(Instrument instrument) => SynthProject.Project(SynthProject.InstrumentTrack("keys", instrument));

    [Fact]
    public async Task AQueuedChunkRetainsItsOwnPassUntilTheAudioThreadConsumesIt()
    {
        LiveHost host = HostOf(Clips());
        await Send(host, Keys(InstrumentPresets.CreateSynth("Soft Keys")), 1);
        PlaybackRing ring = new(Chunk, 2);
        ring.Connect();
        host.Play(1, 7);
        ring.Push(host.RenderChunk());
        host.Stop();
        host.Play(1, 8);
        ring.Push(host.RenderChunk());
        Assert.Equal(7, ring.Pass);
        ring.Process(Chunk);
        Assert.Equal(8, ring.Pass);
    }

    [Fact]
    public async Task CountInAdvancesTheOutputClockButKeepsTheProjectAtTheCue()
    {
        LiveHost host = HostOf(Clips());
        ProjectDocument song = Keys(InstrumentPresets.CreateSynth("Soft Keys")) with { Bpm = 120, TimeSignature = new TimeSignature(7, 8) };
        await Send(host, song, 1);
        host.Seek(0.25);
        host.Play(1);
        byte[] first = host.RenderChunk();
        Assert.Equal(-12000, BinaryPrimitives.ReadDoubleLittleEndian(first));
        Assert.Equal(LiveHost.Audible, BinaryPrimitives.ReadDoubleLittleEndian(first.AsSpan(8)));
        Assert.NotEqual(0, Left(first, 1));
        Assert.Equal(2000, Status(host).Position);
        for (int index = 1; index <= 110; index++)
        {
            Assert.Equal((index * Chunk) - 12000, BinaryPrimitives.ReadDoubleLittleEndian(host.RenderChunk()));
        }
        Assert.Equal((111 * Chunk) - 12000, Status(host).Position);
    }

    [Fact]
    public async Task TheSynthSoundsEvenWithoutClipsAndLeavesTheSongStopped()
    {
        LiveHost host = HostOf(Clips());
        await Send(host, Keys(InstrumentPresets.CreateSynth("Soft Keys")), 1);
        host.Seek(2);
        TrackId track = TrackId.From("keys");
        await host.NoteOnAsync(track, 64, 0);
        Assert.Equal(0, Left(host.RenderChunk(), 80));
        await host.NoteOnAsync(track, 64, 110);
        byte[] chunk = host.RenderChunk();
        Assert.Equal(LiveHost.Audible, BinaryPrimitives.ReadDoubleLittleEndian(chunk.AsSpan(8)));
        Assert.Contains(Enumerable.Range(0, Chunk), i => Math.Abs(Left(chunk, i)) > 1e-5);
        Assert.Equal(Rate * 2, BinaryPrimitives.ReadDoubleLittleEndian(chunk));
        host.NoteOff();
        host.RenderChunk();
        Assert.Equal(0, Left(host.RenderChunk(), 80));
        Assert.Equal(TransportState.Stopped, Status(host).State);
    }

    [Fact]
    public async Task RapidCachedNotesCarryTheOutgoingFadeIntoTheNewAttack()
    {
        FakeClips clips = Clips("tone");
        LiveHost host = HostOf(clips);
        SamplerInstrument sampler = InstrumentPresets.CreateSampler() with { Sample = MediaId.From("tone"), SampleName = "tone" };
        await Send(host, Keys(sampler), 1);
        TrackId track = TrackId.From("keys");
        await host.NoteOnAsync(track, 60, 127);
        float held = Left(host.RenderChunk(), Chunk - 1);
        Assert.True(held > 0);

        host.NoteOff();
        await host.NoteOnAsync(track, 62, 127);
        await host.NoteOnAsync(track, 64, 32);
        byte[] next = host.RenderChunk();
        Assert.InRange(Left(next, 0), held * 0.9f, held * 1.1f);
        Assert.Equal(held * 32 / 127, Left(next, Chunk - 1), 5);
        Assert.Single(clips.Fetched);
    }

    [Fact]
    public async Task ReleasingTheKeyStopsEvenAOneShotAndChangingInstrumentsStopsARetrigger()
    {
        FakeClips clips = Clips("tone");
        LiveHost host = HostOf(clips);
        SamplerInstrument sampler = InstrumentPresets.CreateSampler() with
        {
            Sample = MediaId.From("tone"),
            SampleName = "tone",
            OneShot = true,
        };
        await Send(host, Keys(sampler), 1);
        TrackId track = TrackId.From("keys");
        await host.NoteOnAsync(track, 60, 127);
        float loud = Left(host.RenderChunk(), 100);
        Assert.True(loud > 0);
        host.NoteOff();
        host.RenderChunk();
        Assert.Equal(0, Left(host.RenderChunk(), 100));
        await host.NoteOnAsync(track, 60, 64);
        Assert.Equal(loud * 64 / 127, Left(host.RenderChunk(), 100), 5);
        Assert.Single(clips.Fetched);
        await Send(host, Keys(InstrumentPresets.CreateSynth("Soft Keys")), 2);
        host.RenderChunk();
        Assert.Equal(0, Left(host.RenderChunk(), 100));
    }

    [Fact]
    public async Task ReleasingBeforeTheSampleArrivesCannotSoundALateNote()
    {
        FakeClips clips = Clips("tone");
        LiveHost host = HostOf(clips);
        await Send(host, Keys(InstrumentPresets.CreateSampler() with { Sample = MediaId.From("tone"), SampleName = "tone" }), 1);
        clips.Gate = new TaskCompletionSource();
        Task pending = host.NoteOnAsync(TrackId.From("keys"), 60, 100);
        Assert.False(pending.IsCompleted);
        host.NoteOff();
        clips.Gate.SetResult();
        await pending;
        Assert.Equal(0, Left(host.RenderChunk(), 100));
    }

    private static string Preview(string id)
    {
        BeatLane lane = new() { Id = BeatLaneId.From("pad"), Media = MediaId.From(id), Name = "Kick", Gain = 0.5, Steps = [true] };
        ProjectDocument document = Document("beat") with { Bpm = 120, BeatPattern = new BeatPattern { Steps = 1, Swing = 0, Lanes = [lane] } };
        return ProjectJson.Write(document);
    }

    private static float Left(byte[] chunk, int frame) => BinaryPrimitives.ReadSingleLittleEndian(chunk.AsSpan(LiveHost.HeaderBytes + frame * 4));

    [Fact]
    public async Task ABeatCanLoopInsideAChunkWithoutMovingTheTransport()
    {
        FakeClips clips = Clips("kick");
        clips.Audio[MediaId.From("kick")] = new PcmAudio(Rate, [[0.5f]]);
        LiveHost host = HostOf(clips);
        await Send(host, Document("song"), 1);
        host.Seek(2);
        await host.AuditionBeatAsync(Preview("kick"), true);
        byte[] chunk = host.RenderChunk();
        Assert.Equal(0.25f, Left(chunk, 0));
        Assert.Equal(0, Left(chunk, 1));
        Assert.Equal(LiveHost.Audible, BinaryPrimitives.ReadDoubleLittleEndian(chunk.AsSpan(8)));
        for (int i = 1; i < 8; i++)
        {
            chunk = host.RenderChunk();
        }
        Assert.Equal(Rate * 2, BinaryPrimitives.ReadDoubleLittleEndian(chunk));
        Assert.Equal(0.25f, Left(chunk, 1000 - 7 * Chunk));
        host.StopBeat();
        Assert.Equal(LiveHost.PlanNotPlaying, BinaryPrimitives.ReadDoubleLittleEndian(host.RenderChunk().AsSpan(8)));
        Assert.Single(clips.Fetched);
    }

    [Fact]
    public async Task ALoopKeepsEveryHitThatIsStillRinging()
    {
        FakeClips clips = Clips("tone");
        clips.Audio[MediaId.From("tone")] = Signals.Constant(0.2f, 0.5, Rate);
        LiveHost host = HostOf(clips);
        await host.AuditionBeatAsync(Preview("tone"), true);
        for (int offset = 0; offset < Rate; offset += Chunk)
        {
            byte[] chunk = host.RenderChunk();
            for (int i = 0; i < Chunk; i++)
            {
                int ringing = Math.Min(4, 1 + (offset + i) / 1000);
                Assert.Equal(0.1f * ringing, Left(chunk, i), 5);
            }
        }
    }

    [Theory]
    [InlineData(120, false)]
    [InlineData(138, false)]
    [InlineData(120, true)]
    public async Task FullSwingSoundsTheLastHitOnEveryFollowingDownbeat(double bpm, bool first)
    {
        FakeClips clips = Clips("kick");
        clips.Audio[MediaId.From("kick")] = new PcmAudio(Rate, [[0.5f, 0.3f]]);
        LiveHost host = HostOf(clips);
        ProjectDocument drum = ProjectJson.Read(Preview("kick"));
        BeatLane lane = drum.BeatPattern.Lanes[0] with { Steps = [first, true] };
        BeatPattern pattern = drum.BeatPattern with { Steps = 2, Swing = 1, Lanes = [lane] };
        await host.AuditionBeatAsync(ProjectJson.Write(drum with { Bpm = bpm, BeatPattern = pattern }), true);
        double period = 30 / bpm;
        long end = RenderPlan.Frames(6 * period, Rate);
        int pass = 0;
        float downbeat = first ? 0.5f : 0.25f;
        for (int offset = 0; offset < end; offset += Chunk)
        {
            byte[] chunk = host.RenderChunk();
            for (int i = 0; i < Chunk; i++)
            {
                long frame = offset + i;
                if (frame == RenderPlan.Frames((pass + 1) * period, Rate))
                {
                    pass++;
                }
                long phase = frame - RenderPlan.Frames(pass * period, Rate);
                float hit = pass > 0 ? downbeat : first ? 0.25f : 0;
                Assert.Equal(phase == 0 ? hit : phase == 1 ? hit * 0.6f : 0, Left(chunk, i), 5);
            }
        }
    }

    [Fact]
    public async Task AOneShotEndsAtTheSampleBoundaryAndReusesTheArrangementsDecodedFile()
    {
        FakeClips clips = Clips("kick");
        LiveHost host = HostOf(clips);
        await Send(host, Document("song", ("track", "kick", false)), 1);
        await host.AuditionBeatAsync(Preview("kick"), false);
        for (int i = 0; i < 125; i++)
        {
            Assert.Equal(0.25f, Left(host.RenderChunk(), 0));
        }
        Assert.Equal(0, Left(host.RenderChunk(), 0));
        Assert.Single(clips.Fetched);
    }

    [Fact]
    public async Task APreviewStoppedDuringLoadingCannotComeBack()
    {
        FakeClips clips = Clips("kick");
        clips.Gate = new TaskCompletionSource();
        LiveHost host = HostOf(clips);
        Task loading = host.AuditionBeatAsync(Preview("kick"), true);
        Assert.False(loading.IsCompleted);
        host.StopBeat();
        clips.Gate.SetResult();
        await loading;
        Assert.Equal(0, Left(host.RenderChunk(), 0));
    }

    [Fact]
    public async Task OnlyTheClipsThatWillBeHeardAreFetchedAndTheChunksCarryTheirTimelinePosition()
    {
        FakeClips clips = Clips("a", "b");
        LiveHost host = HostOf(clips);

        await Send(host, Document("p", ("t1", "a", false), ("t2", "b", true)), 1);
        host.Seek(1);
        host.Play();
        byte[] chunk = host.RenderChunk();

        Assert.Equal([MediaId.From("a")], clips.Fetched);
        Assert.Equal(Rate, BinaryPrimitives.ReadDoubleLittleEndian(chunk));
        Assert.Equal(1, Status(host).Revision);
        Assert.Equal(LiveHost.HeaderBytes + (Chunk * 2 * sizeof(float)), chunk.Length);
    }

    [Fact]
    public async Task ARenameOrTheClickDoesNotRebuildThePlan()
    {
        FakeClips clips = Clips("a");
        LiveHost host = HostOf(clips);
        ProjectDocument first = Document("one", ("t1", "a", false));

        await Send(host, first, 1);
        await Send(host, first with { Name = "two", Metronome = true }, 2);
        AudioClip clip = first.Tracks[0].Clips[0] with { Name = "Take 2" };
        Track renamed = first.Tracks[0] with { Name = "Drums", Color = "#ff0000", Armed = true, Clips = [clip] };
        await Send(host, first with { Tracks = [renamed], Markers = [new Marker { Id = MarkerId.From("k"), Time = 1, Name = "Verse" }] }, 3);

        Assert.Equal(1, Status(host).Revision);
        Assert.Single(clips.Fetched);
    }

    [Fact]
    public async Task AnEditBuildsAFreshPlanFromTheCachedClips()
    {
        FakeClips clips = Clips("a");
        LiveHost host = HostOf(clips);
        ProjectDocument first = Document("p", ("t1", "a", false));

        await Send(host, first, 1);
        await Send(host, first with { MasterVolume = 0.5 }, 2);

        Assert.Equal(2, Status(host).Revision);
        Assert.Single(clips.Fetched);
    }

    [Fact]
    public async Task TheNewestDocumentWinsWhileAnOlderOneIsStillLoading()
    {
        FakeClips clips = Clips("a", "b");
        clips.Gate = new TaskCompletionSource();
        LiveHost host = HostOf(clips);

        Task older = Send(host, Document("p", ("t1", "a", false)), 1);
        await Send(host, Document("p", ("t1", "b", false)), 2);
        clips.Gate.SetResult();
        await older;

        Assert.Equal(2, Status(host).Revision);
        Assert.Equal([MediaId.From("a"), MediaId.From("b")], clips.Fetched);
    }

    [Fact]
    public async Task TheOldPlanKeepsPlayingWhileAnEditWaitsForAClipItDoesNotHaveYet()
    {
        FakeClips clips = Clips("a", "b");
        LiveHost host = HostOf(clips);
        await Send(host, Document("p", ("t1", "a", false)), 1);
        host.Play();
        host.RenderChunk();
        clips.Gate = new TaskCompletionSource();

        Task edit = Send(host, Document("p", ("t1", "a", false), ("t2", "b", false)), 2);
        byte[] chunk = host.RenderChunk();
        bool loading = Status(host).Loading > 0;
        clips.Gate.SetResult();
        await edit;

        host.RenderChunk();

        Assert.True(loading);
        Assert.Contains(chunk.Skip(LiveHost.HeaderBytes), value => value != 0);
        Assert.Equal(2, Status(host).Revision);
    }

    [Fact]
    public async Task AClipThatCannotBeFetchedIsReportedAndTheOldPlanStays()
    {
        FakeClips clips = Clips("a", "b");
        LiveHost host = HostOf(clips);
        await Send(host, Document("p", ("t1", "a", false)), 1);

        clips.Failure = new HttpRequestException("gone");
        await Send(host, Document("p", ("t1", "a", false), ("t2", "b", false)), 2);

        HostStatus status = Status(host);
        Assert.Equal(1, status.Revision);
        Assert.Contains("gone", status.Problem);
    }

    [Fact]
    public async Task ADocumentThatCannotBeReadIsAProblemAndTheTransportStillAnswers()
    {
        LiveHost host = HostOf(Clips("a"));
        host.Play();

        await host.SetDocumentAsync("{\"version\": 4}", 1);
        host.Pause();

        Assert.Contains("could not be read", Status(host).Problem);
        Assert.Equal(TransportState.Paused, Status(host).State);
    }

    [Theory]
    [InlineData(typeof(TaskCanceledException))]
    [InlineData(typeof(OverflowException))]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(InvalidDataException))]
    [InlineData(typeof(WavFormatException))]
    public async Task AClipThatFailsToLoadInAnyOfTheWaysItCanIsAProblemThatNamesTheClip(Type failure)
    {
        FakeClips clips = Clips("a");
        clips.Failure = (Exception)Activator.CreateInstance(failure, ["the cause"])!;
        LiveHost host = HostOf(clips);
        host.Play();

        await Send(host, Document("p", ("t1", "a", false)), 1);
        host.Stop();

        Assert.Contains("c-t1", Status(host).Problem);
        Assert.Equal(TransportState.Stopped, Status(host).State);
    }

    [Fact]
    public async Task AFileThatIsNotFoundIsSaidToBeNotFoundWithTheClipName()
    {
        FakeClips clips = Clips("a");
        clips.Failure = new ClipUnavailableException("was not found: it may have been deleted");
        LiveHost host = HostOf(clips);

        await Send(host, Document("p", ("t1", "a", false)), 1);

        Assert.Equal("The clip \"c-t1\" was not found: it may have been deleted.", Status(host).Problem);
    }
}
