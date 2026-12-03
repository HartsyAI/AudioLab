using AudioLab.Core.Model;
using AudioLab.Core.Playback;

namespace AudioLab.Web.Session;

/// <summary>Records a pass of one track's automation while the transport plays, and commits it when playing stops or pauses (D72, D86).</summary>
/// <remarks>
/// A pass begins when the transport starts playing with a lane in a recording mode the screen can choose. It ends when the transport stops or
/// pauses, and that commits it. A drop (Escape, a project switch) ends it without a commit and says nothing; a lost connection or a failed engine
/// ends it without a commit and says why through <see cref="Notice"/>. The samples are the transport's own ticks, so there is no second clock.
/// A new pass waits until the commit of the last one has landed.
/// </remarks>
public sealed class AutomationRecorder : IDisposable
{
    // A playhead that moves further than this between two ticks was seeked, not played: a new segment starts there, so no ramp crosses it.
    private const double SeekGap = 0.5;

    private IPlaybackTransport? _transport;

    private Func<AutomationTarget?>? _target;

    private Func<TrackId, AutomationParameter, AutomationPass, AutomationMode?, Task>? _commit;

    private AutomationWriter? _writer;

    private AutomationTarget? _pass;

    private TransportState _last = TransportState.Stopped;

    private Task _committing = Task.CompletedTask;

    private double _time;

    private double _value;

    private bool _settling;

    private GrabSource? _owner;

    /// <summary>Whether a pass is recording now.</summary>
    public bool Passing => _writer is { Passing: true };

    /// <summary>Raised with a sentence when a pass is not written or cannot start, so the page can say why.</summary>
    public event Action<string>? Notice;

    /// <summary>Starts following a transport: the target names the lane a new pass writes, and commit receives a finished pass.</summary>
    /// <param name="transport">The transport whose ticks are the samples.</param>
    /// <param name="target">The lane in a recording mode, or null; read when playing begins.</param>
    /// <param name="commit">Commits a pass with the mode to set after it; the same path every edit takes.</param>
    public void Open(
        IPlaybackTransport transport,
        Func<AutomationTarget?> target,
        Func<TrackId, AutomationParameter, AutomationPass, AutomationMode?, Task> commit)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(commit);
        Close();
        _transport = transport;
        _target = target;
        _commit = commit;
        _last = transport.Transport;
        transport.Changed += OnTransport;
    }

    /// <summary>Stops following the transport and drops any pass, which commits nothing.</summary>
    public void Close()
    {
        Drop();
        if (_transport is not null)
        {
            _transport.Changed -= OnTransport;
        }
        _transport = null;
        _target = null;
        _commit = null;
    }

    /// <summary>Whether a point drag of this lane is the held control of the pass: the lane and parameter are the pass's, in touch or latch.</summary>
    /// <param name="track">The track whose lane is dragged.</param>
    /// <param name="parameter">The parameter the lane shows now.</param>
    public bool RecordsLane(TrackId track, AutomationParameter parameter) =>
        Records(track) && _pass is { } pass && pass.Parameter == parameter && pass.Mode is AutomationMode.Touch or AutomationMode.Latch;

    /// <summary>Whether a pass is recording this track's lane, in any mode: no point of that lane may change while it records.</summary>
    /// <remarks>The pass's own target is read here, and the live lane is checked on each transport tick (<see cref="LiveMatches"/>), so a change of
    /// the lane is seen by the next tick at the latest; a grab asks the live lane itself.</remarks>
    /// <param name="track">The track whose lane is asked about.</param>
    public bool Records(TrackId track) => Passing && _pass is { } pass && pass.Track == track;

    /// <summary>The control is grabbed at the playhead with a value: a touch or latch segment starts.</summary>
    /// <param name="track">The track whose lane is grabbed.</param>
    /// <param name="parameter">The parameter the lane shows.</param>
    /// <param name="value">The value the control holds.</param>
    /// <param name="source">Where the grab comes from; one grab is held at a time, whatever its source.</param>
    /// <returns>Whether the grab was taken: no lane records, or a grab is already held by any source, refuses it.</returns>
    public bool Grab(TrackId track, AutomationParameter parameter, double value, GrabSource source)
    {
        if (!RecordsLane(track, parameter) || Holding || !LiveMatches())
        {
            return false;
        }
        _value = value;
        _time = _transport!.Position;
        if (!_writer!.Grab(_time, value))
        {
            return false;
        }
        _owner = source;
        return true;
    }

    /// <summary>Whether a grab is held now, from any source.</summary>
    public bool Holding => _writer is { Held: true };

    /// <summary>Whether a grab is held now by this source.</summary>
    /// <param name="source">The source asked about.</param>
    public bool HoldingBy(GrabSource source) => Holding && _owner == source;

    /// <summary>Whether a grab of this lane by this source would be refused because another source holds one now (D86).</summary>
    /// <param name="track">The track whose lane would be grabbed.</param>
    /// <param name="parameter">The parameter the lane shows.</param>
    /// <param name="source">The source that would grab.</param>
    public bool HeldElsewhere(TrackId track, AutomationParameter parameter, GrabSource source) =>
        RecordsLane(track, parameter) && Holding && _owner != source;

    /// <summary>Whether the last release of a grab is followed by a send of its value, which the screen must not write as a track gain.</summary>
    /// <remarks>Reading clears it, so the send it belongs to takes it once; a release with no send leaves nothing to take.</remarks>
    public bool TakeSettling()
    {
        bool settling = _settling;
        _settling = false;
        return settling;
    }

    /// <summary>The held control moved to a value; the next sample and the release record it.</summary>
    /// <param name="track">The track whose lane is held.</param>
    /// <param name="value">The value the control holds now.</param>
    /// <param name="source">The source that holds the grab; another source moves nothing.</param>
    public void Move(TrackId track, double value, GrabSource source)
    {
        if (Records(track) && _owner == source)
        {
            _value = value;
        }
    }

    /// <summary>The control is let go at the playhead with a value: the segment ends, and a latch keeps this value.</summary>
    /// <param name="track">The track whose lane is released.</param>
    /// <param name="value">The value the control holds on release.</param>
    /// <param name="source">The source that holds the grab; another source releases nothing.</param>
    /// <param name="sends">Whether the control sends its value after this release, so the send, not the lane, writes a fader that moved.</param>
    public void Release(TrackId track, double value, GrabSource source, bool sends = false)
    {
        if (!Records(track) || !Holding || _owner != source)
        {
            return;
        }
        _value = value;
        _settling = sends;
        _time = _transport!.Position;
        _writer!.Release(_time, value);
        _owner = null;
    }

    /// <summary>A grab taken down without a release drops the pass it fed (D86); a source that does not hold the grab drops nothing.</summary>
    /// <param name="track">The track whose lane the grab was on.</param>
    /// <param name="source">The source whose grab was taken down.</param>
    public void Cancel(TrackId track, GrabSource source)
    {
        if (Records(track) && HoldingBy(source))
        {
            Drop();
        }
    }

    /// <summary>Drops the pass that is recording, if any; nothing is committed and the transport keeps playing.</summary>
    public void Drop()
    {
        _writer = null;
        _pass = null;
        _owner = null;
        _settling = false;
    }

    /// <summary>Drops the pass that is recording because the page lost its connection or its project; the reason is raised as a notice.</summary>
    /// <param name="reason">A sentence that says why the pass was not written.</param>
    public void Lost(string reason)
    {
        if (!Passing)
        {
            return;
        }
        Drop();
        Notice?.Invoke(reason);
    }

    private void OnTransport()
    {
        if (_transport is null)
        {
            return;
        }
        TransportState now = _transport.Transport;
        bool began = now == TransportState.Playing && _last != TransportState.Playing;
        _last = now;
        // The lane may have changed under the pass (its mode, its parameter or its track): what it recorded is not written.
        if (Passing && !LiveMatches())
        {
            Lost("The lane changed while the pass recorded, so the pass was not written.");
            return;
        }
        if (Passing && now != TransportState.Playing)
        {
            if (!_transport.EngineRunning)
            {
                Lost("The audio engine stopped, so the pass was not written.");
                return;
            }
            Finish();
            return;
        }
        if (Passing)
        {
            double position = _transport.Position;
            if (position < _time || position - _time > SeekGap)
            {
                _writer!.Jump(position, Current());
            }
            _writer!.Sample(position, Current());
            _time = position;
            return;
        }
        if (began && _target?.Invoke() is { } target && target.Mode is AutomationMode.Write or AutomationMode.Touch or AutomationMode.Latch)
        {
            if (!_committing.IsCompleted)
            {
                Notice?.Invoke("The last pass is still being written; a new pass starts when it lands.");
                return;
            }
            Begin(target);
        }
    }

    // The lane the screen now records is the pass's own: the mode the pass began in still holds, or the pass is not written.
    private bool LiveMatches() => _pass is { } pass && _target?.Invoke() is { } live
        && live.Track == pass.Track && live.Parameter == pass.Parameter && live.Mode == pass.Mode;

    private void Begin(AutomationTarget target)
    {
        _pass = target;
        _writer = new AutomationWriter(target.Mode, target.Parameter);
        _value = target.Resting();
        _time = _transport!.Position;
        _writer.Begin(_time, _value);
    }

    // A write pass records the control as it rests; touch and latch record the value the user holds, which a latch keeps after the release.
    private double Current() => _pass is { Mode: AutomationMode.Write } write ? write.Resting() : _value;

    private void Finish()
    {
        AutomationWriter writer = _writer!;
        AutomationTarget target = _pass!.Value;
        double last = Current();
        Drop();
        AutomationPass? pass = writer.Stop(_time, last);
        if (pass is not { } committed)
        {
            return;
        }
        // A write pass ends by handing the lane to touch, in the same gesture as its commits (D73).
        AutomationMode? after = target.Mode == AutomationMode.Write ? AutomationMode.Touch : null;
        _committing = _commit!(target.Track, target.Parameter, committed, after);
    }

    /// <inheritdoc />
    public void Dispose() => Close();
}
