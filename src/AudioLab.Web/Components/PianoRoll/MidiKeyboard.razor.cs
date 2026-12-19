using AudioLab.Core.Model;
using AudioLab.Web.Interop;
using AudioLab.Web.Services;
using AudioLab.Web.Session.Roll;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Components.PianoRoll;

/// <summary>Opt-in keyboard monitoring for the current clip. No hardware permission is requested at render time.</summary>
public sealed partial class MidiKeyboard : IAsyncDisposable
{
    private IMidiPorts? _ports;
    private string? _connected;
    private string? _error;
    private int _turn;
    private bool _busy;
    private bool _open;

    /// <summary>The instrument selected in the roll.</summary>
    [Parameter, EditorRequired]
    public TrackId Track { get; set; }

    [Inject]
    private NoteAudition Sound { get; set; } = default!;

    [Inject]
    private PlaybackService Playback { get; set; } = default!;

    [Inject]
    private ToastService Toasts { get; set; } = default!;

    [Inject]
    private MidiAccess Access { get; set; } = default!;

    private string? Reason => Access.Request is null ? "Web MIDI is unavailable in this browser." : Sound.Unavailable;

    private void Show()
    {
        _error = null;
        _open = true;
    }

    private Task ChangedAsync(bool open) => open ? Task.CompletedTask : CloseAsync();

    private async Task ListAsync()
    {
        if (Access.Request is not { } request || !_open || _busy || _ports is not null)
        {
            return;
        }
        int turn = ++_turn;
        _busy = true;
        _error = null;
        try
        {
            IMidiPorts ports = await request();
            if (turn != _turn || ports.Names.Count == 0)
            {
                if (turn == _turn)
                {
                    _error = "No MIDI inputs found. Connect a keyboard and list inputs again.";
                }
                await ports.DisposeAsync();
                return;
            }
            _ports = ports;
        }
        catch (InvalidOperationException exception)
        {
            if (turn == _turn)
            {
                _error = exception.Message;
            }
        }
        finally
        {
            if (turn == _turn)
            {
                _busy = false;
            }
        }
    }

    private async Task ListenAsync(IMidiPorts ports, int index)
    {
        if (_busy || !ReferenceEquals(_ports, ports))
        {
            return;
        }
        _busy = true;
        try
        {
            if (!await Playback.PrepareMidiAsync())
            {
                throw new InvalidOperationException(Playback.Problem ?? "The audio engine is not ready. Try again.");
            }
            if (!ReferenceEquals(_ports, ports))
            {
                return;
            }
            await ports.ListenAsync(index, (status, key, value, age) => _ = ReceiveAsync(ports, status, key, value, age),
                () => _ = DisconnectAsync(ports, "MIDI input disconnected."));
            if (ReferenceEquals(_ports, ports))
            {
                _connected = ports.Names[index];
                _lastPlayback = (Playback.Transport, Playback.Looping, Playback.EngineRunning);
                Playback.Changed += PlaybackChanged;
                _open = false;
                _busy = false;
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or OperationCanceledException or IOException)
        {
            await DisconnectAsync(ports, exception.Message);
        }
    }

    private async Task ReceiveAsync(IMidiPorts ports, int status, int key, int value, double age)
    {
        if (ReferenceEquals(ports, _ports))
        {
            try
            {
                if (_performance is { } pass && Playback.RecordingTime(age) is { } position)
                {
                    pass.Receive(position, status, key, value);
                }
                await Sound.MidiAsync(ports, Track, status, key, value);
            }
            catch (Exception exception) when (exception is InvalidOperationException or OperationCanceledException or IOException)
            {
                await DisconnectAsync(ports, exception.Message);
            }
        }
    }

    private async Task DisconnectAsync(IMidiPorts ports, string message)
    {
        if (ReferenceEquals(ports, _ports))
        {
            Task closing = CloseAsync();
            Toasts.Show(ToastKind.Warning, message);
            StateHasChanged();
            await closing;
        }
    }

    private async Task CloseAsync()
    {
        _turn++;
        _open = false;
        _busy = false;
        _connected = null;
        Playback.Changed -= PlaybackChanged;
        if (_ports is { } ports)
        {
            _ports = null;
            Task saving = StopRecordingAsync();
            try
            {
                await Sound.ReleaseMidiAsync(ports);
            }
            finally
            {
                await ports.DisposeAsync();
            }
            await saving;
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        _disposed = true;
        return new(CloseAsync());
    }
}
