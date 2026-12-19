using AudioLab.Server.Media;
using HartsyInference.Audio.Frontends;
using HartsyInference.Audio.Models.Chatterbox;
using HartsyInference.Audio.Models.CosyVoice;
using HartsyInference.Audio.Pipelines;
using HartsyInference.Core.Backends;
using HartsyInference.Core.Tensors;
using HartsyInference.Engine;
using HartsyInference.ModelAssets.SafeTensors;
using HartsyInference.ModelAssets.Tokenizers;

namespace AudioLab.Server.Generation;

/// <summary>Derives speaker conditioning from just the supplied audio. No voice embedding is persisted.</summary>
internal sealed class ChatterboxSpeech : IReferenceSpeech
{
    /// <inheritdoc />
    public float[] Synthesize(ChatterboxFiles files, string text, float[] reference, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using FileStream input = File.OpenRead(files.Tokenizer);
        ChatterboxEnTokenizer tokenizer = new(input);
        int[] tokens = tokenizer.EncodeWithStartStop(ChatterboxTextNormalizer.Normalize(text));
        ChatterboxConfig config = ChatterboxConfig.Default;
        if (tokens.Length <= 2 || tokens.Length > config.MaxTextTokens)
        {
            throw new MediaRejectedException("Enter a shorter passage of English text for Chatterbox.");
        }

        using IBackend backend = BackendFactory.Create("cpu");
        using SafeTensorsLoader speech = new();
        using SafeTensorsLoader generator = new();
        using SafeTensorsLoader voice = new();
        Dictionary<string, Tensor> weights = new(StringComparer.Ordinal);
        Load(speech, files.Text, "t3.");
        Load(generator, files.Flow, "s3gen.");
        Load(voice, files.Voice, "ve.");
        CosyVoiceConfig cosy = CosyVoiceConfig.V2_0_5B;
        using ChatterboxT3 t3 = new(config);
        using CosyVoiceFlow flow = new(cosy);
        using HiFTNetVocoder vocoder = new(cosy.Hift);
        using CamPlusSpeakerEncoder speaker = ChatterboxPipeline.CreateSpeakerEncoder(cosy.Flow.SpeakerEmbedDim);
        using S3Tokenizer audio = new();
        using ChatterboxVoiceEncoder encoder = new();
        using ChatterboxPipeline pipeline = new(config, t3, flow, vocoder, speaker, audio, encoder);
        pipeline.LoadWeights(weights);
        cancellationToken.ThrowIfCancellationRequested();
        return pipeline.Synthesize(backend, tokens, refSpeakerEmbed: null, config.Exaggeration, Random.Shared.Next(),
            referenceAudio: reference, referenceSampleRate: config.SampleRate, cfgWeight: config.CfgWeight);

        void Load(SafeTensorsLoader loader, string path, string prefix)
        {
            cancellationToken.ThrowIfCancellationRequested();
            loader.Load(path);
            foreach ((string key, Tensor tensor) in loader.GetAllTensors())
            {
                weights.Add(prefix + key, tensor);
            }
        }
    }
}
