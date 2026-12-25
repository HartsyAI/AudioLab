using AudioLab.Audio;
using HartsyInference.Engine;
using HartsyInference.Engine.Registry;

namespace AudioLab.Server.Stems;

/// <summary>Runs the selected local checkpoint through the engine's stereo float path.</summary>
internal sealed class LocalStemSeparator : IStemSeparator
{
    /// <inheritdoc />
    public (float[] Left, float[] Right)[] Separate(string path, StemSeparatorInfo config, PcmAudio audio, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using InferenceEngine engine = new(StemCatalog.AutomaticDevice(config) ? "auto" : "cpu");
        float[] left = audio.Channel(0).ToArray();
        float[] right = audio.Channel(audio.ChannelCount - 1).ToArray();
        return engine.Fx.SeparateLocal(config, path, left, right, cancellationToken);
    }
}
