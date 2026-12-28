using AudioLab.Core.Model;
using AudioLab.Core.Rules;

namespace AudioLab.Devices;

/// <summary>Snapshots the armed audio tracks and records them on one device clock.</summary>
public sealed class ArmedRecorder : IDisposable
{
    private readonly Dictionary<TrackId, TrackInput> _inputs = [];
    private readonly TakeRecorder _recorder;

    /// <summary>Validates every routing choice before opening the stream. The host resolves the system default device at capture time.</summary>
    public ArmedRecorder(IAudioDevice device, AudioStreamOptions options, string? defaultInputId, IEnumerable<Track> tracks,
        int maxFrames, int latencyFrames = 0, RecordingCue? backing = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(tracks);
        options.Validate();
        if (string.IsNullOrEmpty(options.InputDeviceId)
            || !device.Devices().Any(input => input.Id == options.InputDeviceId && input.InputChannels >= options.InputChannels))
        {
            throw new ArgumentException("The selected device does not offer these inputs.", nameof(options));
        }
        foreach (Track track in tracks)
        {
            if (!track.Armed || !TrackRules.HasAudioInput(track.Kind))
            {
                continue;
            }
            TrackInput input = track.Input;
            if ((input.DeviceId ?? defaultInputId) != options.InputDeviceId)
            {
                throw new ArgumentException($"Select the active input device on {track.Name}.", nameof(tracks));
            }
            bool supported = input.Channels switch
            {
                InputChannelMode.Single => input.Channel >= 1 && input.Channel <= options.InputChannels,
                InputChannelMode.Stereo => input.Channel is null && options.InputChannels >= 2,
                InputChannelMode.Mono => input.Channel is null,
                _ => false,
            };
            if (!supported)
            {
                throw new ArgumentException($"Select available input channels on {track.Name}.", nameof(tracks));
            }
            _inputs.Add(track.Id, input);
        }
        if (_inputs.Count == 0)
        {
            throw new ArgumentException("Arm at least one audio track.", nameof(tracks));
        }
        _recorder = new TakeRecorder(device, options, maxFrames, latencyFrames, backing);
    }

    /// <summary>Starts capturing the whole input once, regardless of the number of tracks.</summary>
    public void Start() => _recorder.Start();

    /// <summary>Stops the stream before any channel splitting, retaining dropout and overflow information.</summary>
    public ArmedTake Stop() => new(_recorder.Stop(), _inputs);

    /// <inheritdoc />
    public void Dispose() => _recorder.Dispose();
}
