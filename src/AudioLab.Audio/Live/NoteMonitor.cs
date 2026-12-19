using AudioLab.Audio.Instruments;
using AudioLab.Core.Model;

namespace AudioLab.Audio.Live;

/// <summary>One held piano-roll voice and any short release fades on a private clock.</summary>
internal sealed class NoteMonitor(PreviewSamples samples, int rate)
{
    private readonly List<InstrumentVoice> _fading = [];
    private ProjectDocument? _document;
    private TrackId? _track;
    private InstrumentVoice? _voice;
    private CancellationTokenSource? _loading;
    private long _frame;

    internal void Follow(ProjectDocument document)
    {
        if (_track is { } id && Sound(document, id) != Sound(_document, id))
        {
            Stop();
        }
        _document = document;
    }

    internal void Stop()
    {
        _track = null;
        _loading?.Cancel();
        if (_voice is { State: VoiceState.Held } voice)
        {
            // Key release also stops long one-shots. Use the same short fade as a stolen voice.
            voice.Take();
        }
    }

    internal async Task StartAsync(TrackId track, int pitch, int velocity)
    {
        Stop();
        if (velocity <= 0)
        {
            return;
        }
        _track = track;
        using CancellationTokenSource stop = new();
        _loading = stop;
        try
        {
            InstrumentVoice voice = Sound(_document, track) switch
            {
                SynthInstrument synth => new SynthVoice(new SynthSettings(synth, rate)),
                SamplerInstrument { Sample: { } id } sampler =>
                    new SamplerVoice(new SamplerSettings(sampler, await samples.LoadAsync(id, stop.Token).ConfigureAwait(false))),
                _ => throw new InvalidOperationException("Choose a synth or assign a sample to the instrument track."),
            };
            stop.Token.ThrowIfCancellationRequested();
            // A voice replaced before it rendered a single sample has nothing to fade. At most one per block can enter the list.
            if (_voice is { } previous && previous.StartFrame < _frame)
            {
                _fading.Add(previous);
            }
            voice.Start(_frame, long.MaxValue / 2, Math.Clamp(pitch, 0, 127), NoteSchedule.Strength(velocity), 0);
            _voice = voice;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // A release, another note or a change of instrument overtook the fetch.
        }
        finally
        {
            if (ReferenceEquals(_loading, stop))
            {
                _loading = null;
            }
        }
    }

    internal bool Mix(Span<float> left, Span<float> right)
    {
        if (_voice is null && _fading.Count == 0)
        {
            return false;
        }
        for (int index = _fading.Count - 1; index >= 0; index--)
        {
            InstrumentVoice tail = _fading[index];
            tail.Render(_frame, left.Length, left, right);
            if (tail.State == VoiceState.Free)
            {
                _fading.RemoveAt(index);
            }
        }
        _voice?.Render(_frame, left.Length, left, right);
        _frame += left.Length;
        for (int i = 0; i < left.Length; i++)
        {
            left[i] = Math.Clamp(left[i], -1, 1);
            right[i] = Math.Clamp(right[i], -1, 1);
        }
        if (_voice?.State == VoiceState.Free)
        {
            _voice = null;
        }
        return true;
    }

    private static Instrument? Sound(ProjectDocument? document, TrackId id) =>
        document?.Tracks.FirstOrDefault(track => track.Id == id)?.Instrument;
}
