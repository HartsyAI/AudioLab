using AudioLab.Core.Model;
using AudioLab.Core.Playback;
using AudioLab.Web.Interop;

namespace AudioLab.Web.Services;

/// <summary>A single audition key, including a pending gesture while the worker starts.</summary>
public sealed partial class PlaybackService : IAuditionSink
{
    private (TrackId Track, int Pitch)? _key;
    private Task<bool>? _noteStartup;
    private int _keyTurn;
    private double? _countCue;
    private int _countPass;

    /// <inheritdoc />
    public string? Unavailable => Available ? null : "This browser cannot start the audio engine.";

    // Start from the user's input selection. An arriving MIDI message is not a browser activation gesture.
    internal Task<bool> PrepareMidiAsync() => _host.Running ? Task.FromResult(true) : StartAsync();

    /// <summary>Starts an already prepared instrument with a count-in calculated by the worker at the cue's tempo.</summary>
    internal void CountIn(int bars)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(bars, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(bars, 2);
        _countCue = Position;
        _countPass = _countPass == int.MaxValue ? 1 : _countPass + 1;
        _commandedPlaying = true;
        _host.Play(bars, _countPass);
    }

    /// <summary>Returns no time for a key received before the cue, even if its callback arrived during playback.</summary>
    internal double? RecordingTime(double messageAge)
    {
        if (_countCue is { } cue)
        {
            if (_worklet is not { Primed: true, Fill: > 0 } worklet || worklet.Pass != _countPass
                || _status is not { State: TransportState.Playing } status)
            {
                return null;
            }
            double heard = (worklet.Position / status.SampleRate) + TimingCorrection(messageAge);
            return heard >= cue ? heard : null;
        }
        return MidiTime(messageAge);
    }

    /// <summary>Project time heard when the input arrived, before browser dispatch and after the audio thread's output latency.</summary>
    public double MidiTime(double messageAge = 0)
    {
        if (!_host.Running || Transport != TransportState.Playing || !Primed)
        {
            return Position;
        }
        return Math.Max(0, Position + TimingCorrection(messageAge));
    }

    private double TimingCorrection(double messageAge) =>
        Math.Clamp(_time.GetElapsedTime(_reportedAt).TotalSeconds, 0, 0.08) - _host.LatencySeconds - messageAge;

    /// <inheritdoc />
    public async Task NoteOnAsync(TrackId track, int pitch, int velocity)
    {
        StopNote();
        if (!Available || velocity <= 0)
        {
            return;
        }
        Instrument? sound = _project?.Document?.Tracks.FirstOrDefault(item => item.Id == track)?.Instrument;
        if (sound is null or SamplerInstrument { Sample: null })
        {
            throw new InvalidOperationException("Choose a synth or assign a sample in Instruments.");
        }
        _key = (track, pitch);
        int turn = ++_keyTurn;
        try
        {
            if (!_host.Running)
            {
                if (Phase != PlaybackPhase.Starting)
                {
                    _noteStartup = StartAsync();
                }
                if (_noteStartup is null || !await _noteStartup)
                {
                    if (turn == _keyTurn)
                    {
                        StopNote();
                        throw new InvalidOperationException(Problem ?? "The audio engine is starting. Try the key again.");
                    }
                    return;
                }
            }
            if (turn == _keyTurn)
            {
                await _host.NoteOnAsync(track.Value, pitch, velocity);
            }
        }
        catch (Exception exception) when (exception is AudioHostException or TimeoutException or OperationCanceledException)
        {
            if (turn == _keyTurn)
            {
                StopNote();
                throw new InvalidOperationException("Check the instrument and its sample in Media, then try again.", exception);
            }
        }
    }

    /// <inheritdoc />
    public Task NoteOffAsync(TrackId track, int pitch)
    {
        if (_key == (track, pitch))
        {
            StopNote();
        }
        return Task.CompletedTask;
    }

    private void StopNote()
    {
        if (_key is not null)
        {
            _key = null;
            _keyTurn++;
            _host.NoteOff();
        }
    }
}
