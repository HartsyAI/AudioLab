using AudioLab.Core.Model;
using AudioLab.Web.Interop;

namespace AudioLab.Web.Services;

/// <summary>A single audition key, including a pending gesture while the worker starts.</summary>
public sealed partial class PlaybackService : IAuditionSink
{
    private (TrackId Track, int Pitch)? _key;
    private Task<bool>? _noteStartup;
    private int _keyTurn;

    /// <inheritdoc />
    public string? Unavailable => Available ? null : "This browser cannot start the audio engine.";

    // Start from the user's input selection. An arriving MIDI message is not a browser activation gesture.
    internal Task<bool> PrepareMidiAsync() => _host.Running ? Task.FromResult(true) : StartAsync();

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
