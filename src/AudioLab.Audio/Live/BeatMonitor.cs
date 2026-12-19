using AudioLab.Audio.Instruments;
using AudioLab.Core.Model;
using AudioLab.Core.Rules;

namespace AudioLab.Audio.Live;

/// <summary>One preview in the audio worker. Its mixer runs on its own clock and shares the project's decoded samples.</summary>
internal sealed class BeatMonitor(IClipSource clips, MediaCache cache, int frames, Func<CancellationToken, Task> pause)
{
    private readonly float[] _left = new float[frames];
    private readonly float[] _right = new float[frames];
    private MixerGraph? _graph;
    private CancellationTokenSource? _loading;
    private long _end;

    internal void Stop()
    {
        _graph = null;
        _loading?.Cancel();
    }

    internal async Task StartAsync(string json, bool loop)
    {
        Stop();
        ProjectDocument document = ProjectJson.Read(json);
        BeatRender render = BeatRender.Prepare(document, 0)
            ?? throw new ArgumentException("No sample has a step to play.", nameof(json));
        using CancellationTokenSource stop = new();
        _loading = stop;
        try
        {
            long length = 0;
            foreach (MediaId id in document.BeatPattern.Lanes.Where(BeatRules.Plays).Select(lane => lane.Media!.Value).Distinct())
            {
                PcmAudio? sample = cache.Get(id);
                if (sample is null)
                {
                    PcmAudio decoded = await clips.LoadAsync(id, pause, stop.Token).ConfigureAwait(false);
                    stop.Token.ThrowIfCancellationRequested();
                    sample = await cache.AddAsync(id, decoded, pause, stop.Token).ConfigureAwait(false);
                    stop.Token.ThrowIfCancellationRequested();
                }
                length = sample.Frames;
            }
            PlanOptions options = new() { SampleRate = cache.SampleRate, Cache = cache, Sources = loop ? render.LoopSources : render.Sources };
            RenderPlan plan = RenderPlan.Create(render.Document, NoMedia.Instance, options);
            _end = loop ? long.MaxValue : Math.Max(1, length);
            _graph = new MixerGraph(plan, frames);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // A newer preview, closing the panel or Stop overtook this fetch.
        }
        finally
        {
            if (ReferenceEquals(_loading, stop))
            {
                _loading = null;
            }
        }
    }

    // Never allocate, fetch or wait on the audio path. The source tracks all overlapping hits on one clock.
    internal bool Mix(Span<float> left, Span<float> right)
    {
        if (_graph is not { } graph)
        {
            return false;
        }
        int count = (int)Math.Min(left.Length, _end - graph.Position);
        graph.Render(_left.AsSpan(0, count), _right.AsSpan(0, count));
        for (int i = 0; i < count; i++)
        {
            left[i] = Math.Clamp(left[i] + _left[i], -1, 1);
            right[i] = Math.Clamp(right[i] + _right[i], -1, 1);
        }
        if (graph.Position == _end)
        {
            _graph = null;
        }
        return true;
    }
}
