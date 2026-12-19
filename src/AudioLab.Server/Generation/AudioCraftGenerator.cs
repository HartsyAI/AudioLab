using AudioLab.Core.Model;
using HartsyInference.Audio.Models.Codecs.EnCodec;
using HartsyInference.Audio.Models.Music;
using HartsyInference.Audio.Pipelines;
using HartsyInference.Core.Backends;
using HartsyInference.Core.Tensors;
using HartsyInference.Diffusion.Models.TextEncoders;
using HartsyInference.Engine;
using HartsyInference.ModelAssets.CheckpointConverters;
using HartsyInference.ModelAssets.Tokenizers;

namespace AudioLab.Server.Generation;

/// <summary>MusicGen Small and AudioGen Medium with installed checkpoints, on the CPU.</summary>
internal sealed class AudioCraftGenerator : ISoundGenerator<AudioCraftFiles>
{
    /// <inheritdoc />
    public (float[] Left, float[] Right) Generate(AudioCraftFiles files, GenerateSound request, CancellationToken cancellationToken)
    {
        bool effects = request.Model == "audiogen";
        MusicGenConfig config = effects ? MusicGenConfig.AudioGen : MusicGenConfig.Small;
        using IBackend backend = BackendFactory.Create("cpu");
        using Tensor prompt = Encode(backend, files.Encoder, effects, request.Prompt, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        (Dictionary<string, Tensor> weights, IDisposable decoderFile) = MusicGenCheckpointConverter.LoadDecoderAny(files.Decoder, castToF32: true);
        using IDisposable decoderLease = decoderFile;
        using MusicGenDecoder decoder = new(config);
        decoder.LoadWeights(weights, prefix: "model.decoder");
        cancellationToken.ThrowIfCancellationRequested();
        (Dictionary<string, Tensor> codecWeights, IDisposable codecFile) = MusicGenCheckpointConverter.LoadEnCodecAny(files.Codec, castToF32: true);
        using IDisposable codecLease = codecFile;
        EnCodec codec = new(effects ? EnCodecConfig.EnCodec16kHz : EnCodecConfig.EnCodec32kHz);
        codec.LoadWeights(codecWeights);
        using MusicGenPipeline pipeline = new(config, decoder, codec);
        cancellationToken.ThrowIfCancellationRequested();

        // EnCodec decodes whole frames. Ask for enough to cover the requested samples, then trim the tail.
        int samples = (int)(request.Duration * config.CodecSampleRate);
        double frames = Math.Ceiling((double)samples * config.CodecFrameRate / config.CodecSampleRate);
        float seconds = (float)(frames / config.CodecFrameRate);
        float[] mono = pipeline.Synthesize(backend, prompt, seconds, request.Seed ?? Random.Shared.Next());
        cancellationToken.ThrowIfCancellationRequested();
        if (mono.Length < samples)
        {
            throw new InvalidDataException("The codec returned an incomplete clip.");
        }
        Array.Resize(ref mono, samples);
        return (mono, mono);
    }

    private static Tensor Encode(IBackend backend, string path, bool effects, string prompt, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        (Dictionary<string, Tensor> weights, IDisposable file) = MusicGenCheckpointConverter.LoadTextEncoderAny(path, castToF32: true);
        using IDisposable lease = file;
        T5TextEncoderConfig config = effects ? new T5TextEncoderConfig
        {
            DModel = 1024,
            DFf = 4096,
            DKv = 64,
            NumHeads = 16,
            NumLayers = 24,
            VocabSize = 32128,
            GatedFeedForward = false,
            UseReluActivation = true,
        } : T5TextEncoderConfig.T5Base;
        using T5TextEncoder text = new(config);
        text.LoadWeights(weights);
        using T5Tokenizer tokenizer = new(maxLength: 256);
        // The decoder attends to every row, including padding, so encode only the real tokens and end marker.
        int[] tokens = [.. tokenizer.EncodeRaw(prompt).Take(255), T5Tokenizer.EosTokenId];
        Tensor states = text.Encode(backend, [tokens], [T5Tokenizer.CreateAttentionMask(tokens)]);
        try
        {
            backend.Sync();
            backend.FreeWeights(text.EnumerateWeights());
            return states;
        }
        catch
        {
            states.Dispose();
            throw;
        }
    }
}
