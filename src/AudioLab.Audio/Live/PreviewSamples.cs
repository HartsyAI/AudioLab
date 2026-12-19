using AudioLab.Core.Model;

namespace AudioLab.Audio.Live;

/// <summary>Resolves an audition sample at the worker rate, sharing the arrangement's decoded files.</summary>
internal sealed class PreviewSamples(IClipSource clips, MediaCache cache, Func<CancellationToken, Task> pause)
{
    internal async Task<PcmAudio> LoadAsync(MediaId id, CancellationToken cancellation)
    {
        if (cache.Get(id) is { } sample)
        {
            return sample;
        }
        PcmAudio decoded = await clips.LoadAsync(id, pause, cancellation).ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();
        PcmAudio added = await cache.AddAsync(id, decoded, pause, cancellation).ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();
        return added;
    }
}
