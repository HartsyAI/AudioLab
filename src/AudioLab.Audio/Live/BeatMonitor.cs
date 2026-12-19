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
    private long _repeatAt;

    internal void Stop()
    {
        _graph = null;
        _loading?.Cancel();
    }

    internal async Task StartAsync(string json, bool loop)
    {
        Stop();
        ProjectDocument document = ProjectJson.Read(json);
        BeatRender render = BeatRender.Prepare(document, 0, loop ? 2 : 1)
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
            PlanOptions options = new() { SampleRate = cache.SampleRate, Cache = cache, Sources = render.Sources };
            RenderPlan plan = RenderPlan.Create(render.Document, NoMedia.Instance, options);
            // Play the first pass once, then repeat the second. A fully swung last step lands on the next downbeat.
            _repeatAt = loop ? RenderPlan.Frames(render.LoopSeconds, cache.SampleRate) : 0;
            _end = loop ? RenderPlan.Frames(2 * render.LoopSeconds, cache.SampleRate) : Math.Max(1, length);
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

    // Never allocate, fetch or wait on the audio path. A wrap can land anywhere inside a worklet chunk.
    internal bool Mix(Span<float> left, Span<float> right)
    {
        if (_graph is not { } graph)
        {
            return false;
        }
        int done = 0;
        while (done < left.Length)
        {
            int count = (int)Math.Min(left.Length - done, _end - graph.Position);
            graph.Render(_left.AsSpan(0, count), _right.AsSpan(0, count));
            for (int i = 0; i < count; i++)
            {
                left[done + i] = Math.Clamp(left[done + i] + _left[i], -1, 1);
                right[done + i] = Math.Clamp(right[done + i] + _right[i], -1, 1);
            }
            done += count;
            if (graph.Position == _end)
            {
                if (_repeatAt == 0)
                {
                    _graph = null;
                    break;
                }
                graph.Seek(_repeatAt);
            }
        }
        return true;
    }
}
