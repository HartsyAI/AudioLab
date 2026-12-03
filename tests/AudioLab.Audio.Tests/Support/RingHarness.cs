using AudioLab.Audio.Live;
using AudioLab.Core.Model;

namespace AudioLab.Audio.Tests.Support;

/// <summary>The rate, chunk and quantum of the ring tests, and a host that plays a constant clip through the ring.</summary>
internal static class RingHarness
{
    public const int Rate = 8000;
    public const int Chunk = 512;
    public const int Slots = 4;
    public const int Quantum = 128;

    private sealed class ConstantClips : IClipSource
    {
        public Task<PcmAudio> LoadAsync(MediaId id, Func<CancellationToken, Task> pause, CancellationToken cancellationToken) =>
            Task.FromResult(Signals.Constant(0.25f, 20, Rate));
    }

    /// <summary>A host with a 20 second clip on one track, ready to play.</summary>
    public static async Task<LiveHost> HostWithPlanAsync()
    {
        LiveHost host = new(new ConstantClips(), Rate, Chunk, _ => Task.CompletedTask);
        Track track = TestProject.Track("t", TrackKind.Audio, TestProject.Clip("c", "m", 0, 20));
        await host.SetDocumentAsync(ProjectJson.Write(TestProject.Create(track)), 1);
        return host;
    }

    /// <summary>One quantum of the audio thread, then the worker answers every credit it is owed when it runs.</summary>
    public static void Tick(LiveHost host, PlaybackRing model, bool workerRuns)
    {
        model.Process(Quantum);
        while (workerRuns && model.Credits > 0)
        {
            model.Push((byte[])host.RenderChunk().Clone());
        }
    }

    /// <summary>A ring that has connected and been primed by the worker.</summary>
    public static PlaybackRing Started(LiveHost host)
    {
        PlaybackRing model = new(Chunk, Slots);
        model.Connect();
        Tick(host, model, workerRuns: true);
        return model;
    }

    /// <summary>Plays the host and tells the ring what the page asked, as the page's port message does.</summary>
    public static void Play(LiveHost host, PlaybackRing model)
    {
        model.Transport(true);
        host.Play();
    }

    /// <summary>Pauses the host and tells the ring what the page asked.</summary>
    public static void Pause(LiveHost host, PlaybackRing model)
    {
        model.Transport(false);
        host.Pause();
    }

    /// <summary>Stops the host and tells the ring what the page asked.</summary>
    public static void Stop(LiveHost host, PlaybackRing model)
    {
        model.Transport(false);
        host.Stop();
    }
}
