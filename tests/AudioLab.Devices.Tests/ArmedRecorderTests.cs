using AudioLab.Audio;
using AudioLab.Core.Model;

namespace AudioLab.Devices.Tests;

/// <summary>One input stream supplies the armed audio tracks and the same punch boundaries for all of them.</summary>
public sealed class ArmedRecorderTests
{
    private static readonly AudioDeviceInfo _input = new("desk", "Interface", 3, 2);
    private static readonly AudioStreamOptions _options = new()
    {
        InputDeviceId = "desk",
        OutputDeviceId = "desk",
        InputChannels = 3,
        OutputChannels = 2,
        SampleRate = 48000,
        BufferFrames = 2,
    };

    private static Track Arm(string name, InputChannelMode mode, int? channel = null) =>
        ProjectDefaults.NewTrack(TrackId.From(name), name, TrackKind.Audio, "#4a9eff") with
        {
            Armed = true,
            Input = new TrackInput("desk", mode, channel),
        };

    /// <summary>Pre-roll and latency are removed once from interleaved input. The recorded routing survives later track changes.</summary>
    [Fact]
    public void RoutesOneCaptureAcrossBuffersAndKeepsTheOpeningAssignments()
    {
        FakeAudioDevice device = new(_input);
        Track third = Arm("three", InputChannelMode.Single, 3);
        Track stereo = Arm("pair", InputChannelMode.Stereo);
        Track mono = Arm("mix", InputChannelMode.Mono) with { Input = new TrackInput(null, InputChannelMode.Mono) };
        Track copy = Arm("copy", InputChannelMode.Single, 3);
        Track[] tracks = [third, stereo, mono, copy, Arm("off", InputChannelMode.Mono) with { Armed = false }];
        using ArmedRecorder recorder = new(device, _options, "desk", tracks, maxFrames: 4, latencyFrames: 1);
        tracks[0] = third with { Input = new TrackInput("desk", InputChannelMode.Single, 1) };
        recorder.Start();
        device.LastStream!.Feed([0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]);
        ArmedTake result = recorder.Stop();
        Assert.Equal(1L, result.Take.StartFrame);
        Assert.Equal(3L, device.LastStream.Callbacks);
        Assert.Equal(0f, device.LastStream.OutputPeak);
        Assert.Equal(1, device.LastStream.StopCount);
        Assert.Equal(new float[] { 3, 6, 9, 12 }, result.Route()[third.Id].Channel(0).ToArray());
        IReadOnlyDictionary<TrackId, PcmAudio> clips = result.Route(1, 2);
        Assert.Equal(4, clips.Count);
        Assert.Same(clips[third.Id], clips[copy.Id]);
        Assert.Equal(48000, clips[mono.Id].SampleRate);
        Assert.Equal(new float[] { 6, 9 }, clips[third.Id].Channel(0).ToArray());
        Assert.Equal(new float[] { 5, 8 }, clips[mono.Id].Channel(0).ToArray());
        Assert.Equal(new float[] { 4, 7 }, clips[stereo.Id].Channel(0).ToArray());
        Assert.Equal(new float[] { 5, 8 }, clips[stereo.Id].Channel(1).ToArray());
        Assert.Throws<ArgumentOutOfRangeException>(() => result.Route(0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => result.Route(-1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => result.Route(int.MaxValue, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => result.Route(3, 2));
    }

    /// <summary>A bad input on any track prevents opening a device and capturing a partial session.</summary>
    [Fact]
    public void RejectsUnavailableRoutingBeforeOpening()
    {
        FakeAudioDevice device = new(_input);
        Track track = Arm("desk", InputChannelMode.Mono);
        foreach (TrackInput invalid in new TrackInput[]
        {
            new(null, InputChannelMode.Mono), new("other", InputChannelMode.Mono), new("desk", InputChannelMode.Stereo, 1),
            new("desk", InputChannelMode.Single, 0), new("desk", InputChannelMode.Single, 4), new("desk", InputChannelMode.Single),
        })
        {
            Track second = Arm("bad", InputChannelMode.Mono) with { Input = invalid };
            Assert.Throws<ArgumentException>(() => new ArmedRecorder(device, _options, "other", [track, second], 4));
        }
        Assert.Throws<ArgumentException>(() => new ArmedRecorder(device, _options, "desk", [track with { Armed = false }], 4));
        Assert.Throws<ArgumentException>(() => new ArmedRecorder(device, _options with { InputChannels = 4 }, "desk", [track], 4));
        Assert.Throws<ArgumentException>(() => new ArmedRecorder(device, _options with { InputChannels = 1 }, "desk",
            [Arm("pair", InputChannelMode.Stereo)], 4));
        Assert.Null(device.LastStream);
    }

    /// <summary>Punch selection cannot hide a truncated recording.</summary>
    [Fact]
    public void OverflowInvalidatesEveryTrackAndEvenShorterPunches()
    {
        FakeAudioDevice device = new(_input);
        Track[] tracks = [Arm("pair", InputChannelMode.Stereo), Arm("mic", InputChannelMode.Single, 3)];
        using ArmedRecorder recorder = new(device, _options, "desk", tracks, maxFrames: 2);
        recorder.Start();
        device.LastStream!.Feed([1, 2, 3, 4, 5, 6, 7, 8, 9]);
        ArmedTake result = recorder.Stop();
        Assert.Equal(1, result.Take.OverflowFrames);
        Assert.Throws<InvalidOperationException>(() => result.Route());
        Assert.Throws<InvalidOperationException>(() => result.Route(0, 1));
    }
}
