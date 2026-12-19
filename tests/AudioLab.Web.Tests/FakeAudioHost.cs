using AudioLab.Core.Playback;
using AudioLab.Web.Interop;

namespace AudioLab.Web.Tests;

/// <summary>An engine host that records what the page asks of it and says what a test makes it say.</summary>
internal sealed class FakeAudioHost : IAudioHost, IAudioOutputs
{
    public bool CanRoute { get; set; }

    public bool CanPrompt => false;

    public TaskCompletionSource? OutputGate { get; set; }

    public List<string> Outputs { get; } = [];

    public Task<IReadOnlyList<AudioOutput>> ListAsync() => Task.FromResult<IReadOnlyList<AudioOutput>>([]);

    public Task<AudioOutput> PromptAsync() => throw new NotSupportedException();

    public async Task RouteAsync(string id)
    {
        if (OutputGate is not null)
        {
            await OutputGate.Task;
        }
        Outputs.Add(id);
    }

    public event Action<HostStatus>? StatusReceived;

    public event Action<WorkletStats>? WorkletReported;

    public event Action<string>? Failed;

    public event Action<string>? Rejected;

    public List<string> Calls { get; } = [];

    public List<(string Json, long Revision)> Documents { get; } = [];

    public Exception? StartFailure { get; set; }

    public bool Running { get; set; }

    public bool Available { get; set; } = true;

    /// <summary>When set, a start waits on it before the engine runs, as the real one waits on its worker.</summary>
    public TaskCompletionSource? StartGate { get; set; }

    public int SampleRate => 48000;

    public double BufferMilliseconds => 93;

    /// <inheritdoc />
    public double LatencySeconds { get; set; }

    public async Task StartAsync(string baseAddress, int budgetMilliseconds, CancellationToken cancellationToken)
    {
        Calls.Add($"start {baseAddress} {budgetMilliseconds}");
        if (StartFailure is not null)
        {
            throw StartFailure;
        }
        if (StartGate is not null)
        {
            await StartGate.Task;
        }
        Running = true;
    }

    public Task SetDocumentAsync(string json, long revision)
    {
        Documents.Add((json, revision));
        return Task.CompletedTask;
    }

    public List<(string Json, bool Loop)> Previews { get; } = [];

    public Exception? PreviewFailure { get; set; }

    public Task AuditionBeatAsync(string json, bool loop)
    {
        Previews.Add((json, loop));
        return PreviewFailure is { } failure ? Task.FromException(failure) : Task.CompletedTask;
    }

    public void StopBeat() => Record("stop beat");

    public Task NoteOnAsync(string track, int pitch, int velocity)
    {
        Record($"on {track} {pitch} {velocity}");
        return Task.CompletedTask;
    }

    public void NoteOff() => Record("off");

    public void Play(int countInBars = 0, int pass = 0) => Record(countInBars == 0 ? "play" : $"count {countInBars} pass {pass}");

    public void Pause() => Record("pause");

    public void Stop() => Record("stop");

    public void Seek(double seconds) => Record($"seek {seconds:0.###}");

    public void SetLoop(bool on, double startSeconds, double endSeconds) => Record($"loop {on} {startSeconds:0.###} {endSeconds:0.###}");

    public void Dispose()
    {
        Calls.Add("dispose");
        Running = false;
    }

    // The real host does nothing for a transport call while it is not running, and so does this one.
    private void Record(string call)
    {
        if (Running)
        {
            Calls.Add(call);
        }
    }

    public void Report(HostStatus status) => StatusReceived?.Invoke(status);

    public void Report(WorkletStats stats) => WorkletReported?.Invoke(stats);

    public void Fail(string reason) => Failed?.Invoke(reason);

    public void Reject(string reason) => Rejected?.Invoke(reason);
}
