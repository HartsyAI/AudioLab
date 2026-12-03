using AudioLab.Core.Model;
using AudioLab.Core.Playback;
using AudioLab.Web.Session;

namespace AudioLab.Web.Tests;

/// <summary>A pass that its lane leaves is not written, and one grab at a time is held by one source: a second grab is refused rather than recorded
/// nowhere (D86).</summary>
public sealed class AutomationRecorderGrabTests
{
    private static readonly TrackId _track = TrackId.From("t1");

    private static readonly TrackId _other = TrackId.From("t2");

    /// <summary>A mode change while the pass plays ends it without a commit, and a grab after it records nothing.</summary>
    [Fact]
    public void AModeChangeDuringAPassEndsItWithoutACommit()
    {
        AutomationMode mode = AutomationMode.Touch;
        Harness harness = new(() => new AutomationTarget(_track, AutomationParameter.Volume, mode, () => 0.4));

        harness.Play(0, 1.0);
        Assert.True(harness.Recorder.Grab(_track, AutomationParameter.Volume, 0.5, GrabSource.Fader));
        harness.Transport.Tick(TransportState.Playing, 1.2);

        mode = AutomationMode.Off;
        harness.Transport.Tick(TransportState.Playing, 1.4);
        Assert.False(harness.Recorder.Passing);
        Assert.False(harness.Recorder.Grab(_track, AutomationParameter.Volume, 0.6, GrabSource.Fader));
        harness.Transport.Tick(TransportState.Stopped, 1.5);

        harness.AssertEndedWithoutCommit();
    }

    /// <summary>A parameter change while the pass plays ends it without a commit: the lane it recorded is no longer the one shown.</summary>
    [Fact]
    public void AParameterChangeDuringAPassEndsItWithoutACommit()
    {
        AutomationParameter parameter = AutomationParameter.Volume;
        Harness harness = new(() => new AutomationTarget(_track, parameter, AutomationMode.Touch, () => 0.4));

        harness.Play(0, 1.0);
        Assert.True(harness.Recorder.Grab(_track, AutomationParameter.Volume, 0.5, GrabSource.Fader));

        parameter = AutomationParameter.Pan;
        harness.Transport.Tick(TransportState.Playing, 1.2);
        harness.Transport.Tick(TransportState.Stopped, 1.3);

        harness.AssertEndedWithoutCommit();
    }

    /// <summary>A track change while the pass plays ends it without a commit: the pass's track is no longer the one the screen records.</summary>
    [Fact]
    public void ATrackChangeDuringAPassEndsItWithoutACommit()
    {
        TrackId track = _track;
        Harness harness = new(() => new AutomationTarget(track, AutomationParameter.Volume, AutomationMode.Touch, () => 0.4));

        harness.Play(0, 1.0);
        Assert.True(harness.Recorder.Grab(_track, AutomationParameter.Volume, 0.5, GrabSource.Fader));

        track = _other;
        harness.Transport.Tick(TransportState.Playing, 1.2);
        harness.Transport.Tick(TransportState.Stopped, 1.3);

        harness.AssertEndedWithoutCommit();
    }

    /// <summary>A second grab while one is held is refused, so the held one keeps its segment and the refusal is visible to the caller.</summary>
    [Fact]
    public void ASecondGrabWhileOneIsHeldIsRefused()
    {
        Harness harness = new(() => new AutomationTarget(_track, AutomationParameter.Volume, AutomationMode.Touch, () => 0.4));
        harness.Play(0, 1.0);

        Assert.True(harness.Recorder.Grab(_track, AutomationParameter.Volume, 0.5, GrabSource.Fader));
        Assert.True(harness.Recorder.Holding);
        Assert.False(harness.Recorder.Grab(_track, AutomationParameter.Volume, 0.9, GrabSource.Fader));
    }

    /// <summary>A grab from another source is refused while one is held, and that source's move and release change nothing of the held grab.</summary>
    [Fact]
    public void AGrabFromAnotherSourceIsRefusedAndItsMovesAndReleaseDoNothing()
    {
        Harness harness = new(() => new AutomationTarget(_track, AutomationParameter.Volume, AutomationMode.Touch, () => 0.4));
        harness.Play(0, 1.0);

        Assert.True(harness.Recorder.Grab(_track, AutomationParameter.Volume, 0.5, GrabSource.Fader));
        Assert.False(harness.Recorder.Grab(_track, AutomationParameter.Volume, 0.9, GrabSource.Lane));
        harness.Recorder.Move(_track, 0.8, GrabSource.Lane);
        harness.Recorder.Release(_track, 0.8, GrabSource.Lane);

        Assert.True(harness.Recorder.Holding);

        harness.Recorder.Release(_track, 0.6, GrabSource.Fader);
        Assert.False(harness.Recorder.Holding);
    }

    /// <summary>A cancel from a source that does not hold the grab keeps the pass; the holder's cancel drops it, with no commit.</summary>
    [Fact]
    public void OnlyTheHolderOfTheGrabDropsThePassByCancelling()
    {
        Harness harness = new(() => new AutomationTarget(_track, AutomationParameter.Volume, AutomationMode.Touch, () => 0.4));
        harness.Play(0, 1.0);

        Assert.True(harness.Recorder.Grab(_track, AutomationParameter.Volume, 0.5, GrabSource.Lane));
        harness.Recorder.Cancel(_track, GrabSource.Fader);
        Assert.True(harness.Recorder.Passing);
        Assert.True(harness.Recorder.HoldingBy(GrabSource.Lane));

        harness.Recorder.Cancel(_track, GrabSource.Lane);
        Assert.False(harness.Recorder.Passing);
        harness.Transport.Tick(TransportState.Stopped, 1.2);
        Assert.Empty(harness.Commits);
    }

    /// <summary>A cancel with no grab held drops nothing: a fader drag that the recorder did not take fed no pass.</summary>
    [Fact]
    public void ACancelWithNoGrabHeldKeepsThePass()
    {
        Harness harness = new(() => new AutomationTarget(_track, AutomationParameter.Volume, AutomationMode.Touch, () => 0.4));
        harness.Play(0, 1.0);

        harness.Recorder.Cancel(_track, GrabSource.Fader);

        Assert.True(harness.Recorder.Passing);
    }

    /// <summary>A lane's grab is not the fader's: the fader's keys are not taken as a grab, and its press is held off (D86).</summary>
    [Fact]
    public void TheGrabIsHeldByItsOwnSourceOnly()
    {
        Harness harness = new(() => new AutomationTarget(_track, AutomationParameter.Volume, AutomationMode.Touch, () => 0.4));
        harness.Play(0, 1.0);
        Assert.False(harness.Recorder.HeldElsewhere(_track, AutomationParameter.Volume, GrabSource.Fader));

        Assert.True(harness.Recorder.Grab(_track, AutomationParameter.Volume, 0.5, GrabSource.Lane));

        Assert.True(harness.Recorder.Holding);
        Assert.True(harness.Recorder.HoldingBy(GrabSource.Lane));
        Assert.False(harness.Recorder.HoldingBy(GrabSource.Fader));
        Assert.True(harness.Recorder.HeldElsewhere(_track, AutomationParameter.Volume, GrabSource.Fader));
        Assert.False(harness.Recorder.HeldElsewhere(_track, AutomationParameter.Volume, GrabSource.Lane));
        Assert.False(harness.Recorder.HeldElsewhere(_other, AutomationParameter.Volume, GrabSource.Fader));
    }

    // A recorder on a fake transport whose lane is what the test says, with its commits and notices kept.
    private sealed class Harness
    {
        private readonly List<AutomationPass> _commits = [];

        private readonly List<string> _notices = [];

        public Harness(Func<AutomationTarget?> target)
        {
            Recorder.Notice += _notices.Add;
            Recorder.Open(
                Transport,
                target,
                (_, _, pass, _) =>
                {
                    _commits.Add(pass);
                    return Task.CompletedTask;
                });
        }

        public FakePlaybackTransport Transport { get; } = new();

        public AutomationRecorder Recorder { get; } = new();

        public IReadOnlyList<AutomationPass> Commits => _commits;

        // Starts a pass: the transport plays from the first position to the second, so the pass has begun by the time it returns.
        public void Play(double from, double to)
        {
            Transport.Tick(TransportState.Playing, from);
            Transport.Tick(TransportState.Playing, to);
        }

        public void AssertEndedWithoutCommit()
        {
            Assert.Empty(_commits);
            Assert.Single(_notices);
        }
    }
}
