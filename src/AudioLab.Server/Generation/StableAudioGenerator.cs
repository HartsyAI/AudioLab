using AudioLab.Core.Model;
using HartsyInference.Audio.Models.Codecs.Oobleck;
using HartsyInference.Core.Backends;
using HartsyInference.Core.Tensors;
using HartsyInference.Diffusion.Models.Denoisers;
using HartsyInference.Diffusion.Models.TextEncoders;
using HartsyInference.Diffusion.Pipelines;
using HartsyInference.Engine;
using HartsyInference.ModelAssets.SafeTensors;
using HartsyInference.ModelAssets.Tokenizers;

namespace AudioLab.Server.Generation;

/// <summary>Runs Open Small using only the four installed files and the engine's embedded T5 tokenizer.</summary>
internal sealed class StableAudioGenerator : ISoundGenerator<StableAudioFiles>
{
    /// <inheritdoc />
    public (float[] Left, float[] Right) Generate(StableAudioFiles files, GenerateSound request, CancellationToken cancellationToken)
    {
        using IBackend backend = BackendFactory.Create("cpu");
        using Tensor prompt = Encode(backend, files.Encoder, request.Prompt, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        using SafeTensorsLoader transformer = new();
        transformer.Load(files.Transformer);
        StableAudioDitConfig config = StableAudioDitConfig.OpenSmall;
        using StableAudioDit dit = new(config);
        dit.LoadWeights(transformer.GetAllTensors());

        cancellationToken.ThrowIfCancellationRequested();
        using SafeTensorsLoader decoder = new();
        decoder.Load(files.Decoder);
        OobleckConfig layout = OobleckConfig.StableAudioOpen;
        OobleckVae vae = new(layout);
        vae.LoadWeights(OobleckKeyRemap.ToFlatSequentialLayout(decoder.GetAllTensors(), layout));
        using SafeTensorsLoader conditioner = new();
        conditioner.Load(files.Conditioner);
        StableAudioNumberEmbedder timing = new(0, (float)config.TimingMaxSeconds);
        timing.LoadWeights(conditioner.GetAllTensors(), "conditioners.seconds_total");

        cancellationToken.ThrowIfCancellationRequested();
        using StableAudioPipeline pipeline = new(backend, dit, vae, timing, config);
        // This engine call has no cancellation token. The generation slot remains occupied until it returns.
        (float[] left, float[] right, int rate, int _) = pipeline.Generate(prompt, request.Duration, request.Steps, request.Seed);
        cancellationToken.ThrowIfCancellationRequested();
        if (rate != config.SampleRate)
        {
            throw new InvalidDataException("Unexpected Stable Audio sample rate.");
        }
        return (left, right);
    }

    private static Tensor Encode(IBackend backend, string path, string prompt, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using SafeTensorsLoader encoder = new();
        encoder.Load(path);
        using T5TextEncoder text = new(T5TextEncoderConfig.T5Base);
        text.LoadWeights(encoder.GetAllTensors());
        using T5Tokenizer tokenizer = new(maxLength: 64);
        Tensor embeddings = text.Encode(backend, [tokenizer.Encode(prompt)]);
        try
        {
            backend.Sync();
            backend.FreeWeights(text.EnumerateWeights());
            return embeddings;
        }
        catch
        {
            embeddings.Dispose();
            throw;
        }
    }
}
