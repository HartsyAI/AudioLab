using AudioLab.Web.Interop;
using AudioLab.Web.Services;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Components;

/// <summary>The master strip's browser output picker. Device identifiers never leave the page.</summary>
public sealed partial class OutputPicker
{
    private bool _open;
    private bool _busy;
    private int _turn;
    private string? _error;
    private string? _notice;
    private IReadOnlyList<AudioOutput> _devices = [];

    [Inject]
    private PlaybackService Playback { get; set; } = default!;

    private void Show() => Changed(true);

    private void Close() => Changed(false);

    private void Changed(bool open)
    {
        _turn++;
        _open = open;
        _error = null;
        _notice = null;
        _devices = [];
        _busy = false;
    }

    private Task ListAsync(IAudioOutputs outputs, bool prompt) => RunAsync(async () =>
    {
        if (prompt)
        {
            AudioOutput selected = await outputs.PromptAsync();
            return (selected.Id.Length == 0 ? [] : [selected], $"Select “Use {selected.Name}” to switch.");
        }
        IReadOnlyList<AudioOutput> list = await outputs.ListAsync();
        return (list, list.Count == 0 ? "The browser has shared only the system default." : null);
    });

    private Task UseAsync(AudioOutput device) => RunAsync(async () =>
    {
        await Playback.RouteAsync(device);
        return (_devices, $"Switched to {device.Name}.");
    });

    private async Task RunAsync(Func<Task<(IReadOnlyList<AudioOutput> Devices, string? Notice)>> operation)
    {
        if (!_open || _busy)
        {
            return;
        }
        int turn = ++_turn;
        _busy = true;
        _error = null;
        _notice = null;
        try
        {
            (IReadOnlyList<AudioOutput> devices, string? notice) = await operation();
            if (turn == _turn)
            {
                _devices = devices;
                _notice = notice;
            }
        }
        catch (AudioHostException exception)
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
}
