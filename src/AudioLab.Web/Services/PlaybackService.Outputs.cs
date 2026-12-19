using AudioLab.Web.Interop;

namespace AudioLab.Web.Services;

/// <summary>Route only this session's monitoring audio. A project never owns the browser's device id.</summary>
public sealed partial class PlaybackService
{
    private bool _routing;

    internal IAudioOutputs? Outputs => Available && _host is IAudioOutputs { CanRoute: true } outputs ? outputs : null;

    internal async Task RouteAsync(AudioOutput output)
    {
        IAudioOutputs outputs = Outputs ?? throw new AudioHostException("This browser uses the system output.");
        if (_routing || Phase == PlaybackPhase.Starting)
        {
            throw new AudioHostException("Wait for the audio engine and try again.");
        }
        _routing = true;
        int generation = _engineGeneration;
        try
        {
            if (!_host.Running && !await StartAsync())
            {
                throw new AudioHostException(Problem ?? "The audio engine did not start.");
            }
            await outputs.RouteAsync(output.Id);
            if (generation != _engineGeneration)
            {
                throw new AudioHostException("The audio engine closed while changing outputs.");
            }
            Changed?.Invoke();
        }
        finally
        {
            _routing = false;
        }
    }
}
