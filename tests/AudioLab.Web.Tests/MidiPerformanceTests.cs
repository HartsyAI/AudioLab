using AudioLab.Core.Api;
using AudioLab.Core.Commands;
using AudioLab.Core.Model;
using AudioLab.Core.Playback;
using AudioLab.Web.Services;
using AudioLab.Web.Session.Roll;

namespace AudioLab.Web.Tests;

/// <summary>Input timing, note ownership, pedal transitions and whole-bar takes.</summary>
public sealed class MidiPerformanceTests
{
    /// <summary>The ring is already behind the audio playhead. Only the device and dispatch delays remain to subtract.</summary>
    [Fact]
    public void InputUsesTheAudiblePlayheadBetweenReports()
    {
        Clock time = new();
        FakeAudioHost host = new() { Running = true, LatencySeconds = 0.023 };
        using HttpClient http = new();
        using PlaybackService playback = new(host, http, time);
        playback.Seek(1.25);
        Assert.Equal(1.25, playback.MidiTime());
        host.Report(new HostStatus(TransportState.Playing, 120000, 48000, 1, 0, null, 10, 0, 0.5, 0, default, []));
        host.Report(new WorkletStats(96000, 2048, 2000, 0, 0, true, 0));
        time.Milliseconds = 37;
        Assert.Equal(2.004, playback.MidiTime(0.010), 8);
        double? ended = null;
        playback.EndingPass += () => ended = playback.MidiTime();
        playback.Seek(15);
        Assert.Equal(2.014, ended!.Value, 8);
    }

    /// <summary>Overlapping channels may hold the same pitch. Repeats and note-on at zero release only the matching key.</summary>
    [Fact]
    public void HeldKeysCloseOnStopAndRetrigger()
    {
        MidiPerformance pass = new(3);
        pass.Receive(2.995, 0x90, 60, 102);
        pass.Receive(3.125, 0x91, 60, 92);
        pass.Receive(3.25, 0x90, 60, 22);
        pass.Receive(3.5, 0x91, 60, 0);
        pass.Receive(3.5, 0x92, 64, 97);
        pass.Receive(3.501, 0x82, 64, 16);
        MidiTake take = pass.Finish(Song.Empty(), 4)!;
        Assert.Equal(3, take.Start);
        Assert.Equal(2, take.Length);
        Assert.Equal([new ImportedNote(60, 0, 0.25, 102), new(60, 0.125, 0.375, 92), new(60, 0.25, 0.75, 22), new(64, 0.5, 0.02, 97)], take.Notes);
    }

    /// <summary>Simultaneous events collapse to one state. Reset and finish both release the pedal.</summary>
    [Fact]
    public void SustainDoesNotRewriteTheRecordedKeyDuration()
    {
        MidiPerformance pass = new(0);
        pass.Receive(0, 0x90, 61, 78);
        pass.Receive(0.125, 0xB0, 64, 127);
        pass.Receive(0.125, 0xB0, 64, 0);
        pass.Receive(0.25, 0xB0, 64, 80);
        pass.Receive(0.25, 0xB1, 64, 70);
        pass.Receive(0.5, 0xB0, 123, 0);
        pass.Receive(0.5, 0xB0, 64, 0);
        pass.Receive(0.75, 255, 0, 0);
        pass.Receive(1, 0xB1, 64, 127);
        MidiTake take = pass.Finish(Song.Empty(), 1.25)!;
        Assert.Equal(0.5, Assert.Single(take.Notes).Duration);
        Assert.Equal([new ImportedControlChange(0.25, 64, 127), new(0.75, 64, 0), new(1, 64, 127), new(1.25, 64, 0)], take.ControlChanges);
    }

    /// <summary>Two bars of 7/8 at 120 then 60 BPM take 5.25 seconds.</summary>
    [Fact]
    public void CompleteBarsFollowTheTempoMap()
    {
        ProjectDocument song = Song.Empty(120, [new TempoChange(TempoChangeId.From("slow"), 2.75, 60)]) with
        {
            TimeSignature = new TimeSignature(7, 8),
        };
        MidiPerformance pass = new(1);
        pass.Receive(1.5, 0x90, 60, 87);
        Assert.Equal(5.25, pass.Finish(song, 2.8)!.Length, 8);
    }

    /// <summary>A stray note-off or a pedal alone does not make an empty clip.</summary>
    [Fact]
    public void NoNotesMeansNoEdit()
    {
        MidiPerformance pass = new(1);
        pass.Receive(1.25, 0x90, 128, 110);
        pass.Receive(1.5, 0x80, 64, 0);
        pass.Receive(1.75, 0xB0, 64, 127);
        Assert.Null(pass.Finish(Song.Empty(), 2));
    }

    private sealed class Clock : TimeProvider
    {
        public long Milliseconds { get; set; }

        public override long TimestampFrequency => 1000;

        public override long GetTimestamp() => Milliseconds;
    }
}
