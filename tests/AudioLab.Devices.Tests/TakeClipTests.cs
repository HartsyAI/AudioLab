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
