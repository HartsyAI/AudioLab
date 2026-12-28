using AudioLab.Audio;
using AudioLab.Core.Commands;
using AudioLab.Core.Model;

namespace AudioLab.Devices.Tests;

/// <summary>A take becomes an audio clip through the same command the server uses, and the clip plays what was fed.</summary>
public sealed class TakeClipTests
{
    private const int Rate = 8000;

    /// <summary>A recorded take, placed as a clip by the server's clip_add command, renders the samples that were fed.</summary>
    [Fact]
    public void ARecordedTakePlaysFromAClipWithTheSamplesItWasFed()
    {
        FakeAudioDevice device = new(new AudioDeviceInfo("mic", "Mic", 1, 0));
        float[] fed = Enumerable.Range(0, Rate).Select(i => (float)Math.Sin(i * 0.05) * 0.5f).ToArray();
        AudioStreamOptions options = new()
        {
            InputDeviceId = "mic",
            SampleRate = Rate,
            BufferFrames = 256,
            InputChannels = 1,
        };
        TakeRecorder recorder = new(device, options, maxFrames: Rate);
        recorder.Start();
        device.LastStream!.Feed(fed);
        RecordedTake take = recorder.Stop();
        recorder.Dispose();

        MediaId media = MediaId.From("take");
        ProjectDocument document = AddClipOf(take, media);
        RenderedAudio rendered = OfflineRenderer.Render(
            document,
            new TakeMedia(media, take.ToPcm()),
            new OfflineOptions { SampleRate = Rate, IncludeTail = false });

        // A mono file is panned to the centre, which the render tests fix at cos(pi/4) on each channel.
        float centre = (float)Math.Cos(Math.PI / 4);
        Assert.Equal(fed.Length, rendered.Frames);
        for (int frame = 0; frame < fed.Length; frame++)
        {
            Assert.Equal(fed[frame] * centre, rendered.Left[frame], 5);
        }
    }

    /// <summary>The first retained input follows the count-in, backing pre-roll and hardware delay, even inside a buffer.</summary>
    [Theory]
    [InlineData(0, 43, 37)]
    [InlineData(1, 0, 0)]
    [InlineData(2, 215, 39)]
    public void BackingAndCaptureShareThePunchFrame(int bars, int preRoll, int latency)
    {
        FakeAudioDevice device = new(new AudioDeviceInfo("desk", "Desk", 1, 2));
        AudioStreamOptions options = new()
        {
            InputDeviceId = "desk",
            OutputDeviceId = "desk",
            SampleRate = Rate,
            BufferFrames = 99,
            InputChannels = 1,
            OutputChannels = 2
        };
        RecordedTake backing = new(new AudioFormat(Rate, 1), Enumerable.Repeat(0.1f, Rate).ToArray(), 0, 0, 0);
        MediaId media = MediaId.From("backing");
        ProjectDocument document = AddClipOf(backing, media);
        RecordingCue cue = new(document, new TakeMedia(media, backing.ToPcm()), 500, preRoll, bars);
        int skip = (bars * 2 * Rate) + preRoll + latency;
        using TakeRecorder recorder = new(device, options, 3, latency, cue);
        recorder.Start();
        float[] input = new float[skip + 3];
        input[^3] = 0.2f;
        input[^2] = 0.4f;
        input[^1] = 0.6f;
        device.LastStream!.Feed(input);
        RecordedTake take = recorder.Stop();
        Assert.Equal(skip, take.StartFrame);
        Assert.Equal(new float[] { 0.2f, 0.4f, 0.6f }, take.Samples);
        Assert.False(take.Truncated);
        Assert.InRange(device.LastStream.OutputPeak, 0.001f, 0.5f);
    }

    /// <summary>A bad cue never opens the input. Stopping during a valid lead-in keeps no audio.</summary>
    [Fact]
    public void CountInDoesNotBecomeRecordedMaterial()
    {
        FakeAudioDevice device = new(new AudioDeviceInfo("desk", "Desk", 1, 2));
        AudioStreamOptions options = new()
        {
            InputDeviceId = "desk",
            OutputDeviceId = "desk",
            SampleRate = Rate,
            BufferFrames = 128,
            InputChannels = 1,
            OutputChannels = 2
        };
        RecordedTake backing = new(new AudioFormat(Rate, 1), new float[Rate], 0, 0, 0);
        MediaId media = MediaId.From("backing");
        RecordingCue cue = new(AddClipOf(backing, media), new TakeMedia(media, backing.ToPcm()), 0, CountInBars: 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => new TakeRecorder(device, options, 1, backing: cue with { PreRollFrames = 1 }));
        Assert.Throws<ArgumentException>(() => new TakeRecorder(device, options with { OutputChannels = 1 }, 1, backing: cue));
        Assert.Null(device.LastStream);
        using TakeRecorder recorder = new(device, options, 1, backing: cue);
        recorder.Start();
        device.LastStream!.Feed(Enumerable.Repeat(0.75f, Rate).ToArray());
        RecordedTake take = recorder.Stop();
        Assert.Empty(take.Samples);
        Assert.Null(take.StartFrame);
        Assert.False(take.Truncated);
        Assert.InRange(device.LastStream.OutputPeak, 0.01f, 0.35f);
    }

    private static ProjectDocument AddClipOf(RecordedTake take, MediaId media)
    {
        TrackId track = TrackId.From("take-track");
        Track[] tracks =
        [
            new Track
            {
                Id = track,
                Name = "Take track",
                Kind = TrackKind.Audio,
                Color = "#4a9eff",
                Volume = 1,
                Pan = 0,
                Muted = false,
                Soloed = false,
                Armed = false,
                Monitor = false,
                Input = new TrackInput(null, InputChannelMode.Mono),
                TakeCount = 0,
                Clips = [],
                MidiClips = [],
                Effects = [],
                Automation = new TrackAutomation { Mode = AutomationMode.Read, Volume = [], Pan = [] },
                Sends = [],
                View = new TrackView { Height = 100, AutomationVisible = false, AutomationParameter = AutomationParameter.Volume },
            },
        ];
        ProjectDocument blank = new()
        {
            Version = ProjectDocument.CurrentVersion,
            Id = ProjectId.From("take-test"),
            Owner = UserId.Local,
            Name = "Take test",
            Bpm = 120,
            TempoMap = [],
            TimeSignature = new TimeSignature(4, 4),
            MasterVolume = 1,
            MasterLimiter = false,
            Metronome = false,
            Markers = [],
            Sections = [],
            Groups = [],
            BeatPattern = new BeatPattern { Steps = 16, Swing = 0, Lanes = [] },
            Tracks = new ValueList<Track>(tracks),
            View = new ProjectView { Ruler = RulerMode.Beats, EditMode = EditMode.Slip, Grid = "1/4" },
        };

        AddClip add = new()
        {
            Project = blank.Id,
            Track = track,
            Media = media,
            Duration = take.Frames / (double)Rate,
            Name = "Take",
        };
        CommandResult result = CoreCommands.CreateRegistry().Execute(blank, add, new IdService());
        return result.Document ?? throw new InvalidOperationException("The take's clip was refused.");
    }
}
