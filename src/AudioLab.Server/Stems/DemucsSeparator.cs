using AudioLab.Audio;
using HartsyInference.Audio.Models.Demucs;
using HartsyInference.Audio.Pipelines;
using HartsyInference.Core.Backends;
using HartsyInference.Engine;
using HartsyInference.ModelAssets.PyTorch;

namespace AudioLab.Server.Stems;

/// <summary>Runs HartsyInference directly on the selected file. Its automatic catalog would download if the file disappeared.</summary>
internal sealed class DemucsSeparator : IStemSeparator
{
    /// <inheritdoc />
    public (float[] Left, float[] Right)[] Separate(string path, HtDemucsConfig config, PcmAudio audio, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using AnyFormatCheckpointLoader loader = new();
        loader.Load(path);
        cancellationToken.ThrowIfCancellationRequested();
        using IBackend backend = BackendFactory.Create("cpu");
        using DemucsPipeline pipeline = new(config);
        pipeline.LoadWeights(loader.GetAllTensors());
        cancellationToken.ThrowIfCancellationRequested();
        float[] left = audio.Channel(0).ToArray();
        float[] right = audio.Channel(audio.ChannelCount - 1).ToArray();
        return pipeline.Separate(backend, left, right);
    }
}
