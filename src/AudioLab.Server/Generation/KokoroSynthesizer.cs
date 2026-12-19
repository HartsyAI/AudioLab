using AudioLab.Core.Model;
using HartsyInference.Audio.Frontends;
using HartsyInference.Audio.Models.Kokoro;
using HartsyInference.Audio.Pipelines;
using HartsyInference.Core.Backends;
using HartsyInference.Core.Tensors;
using HartsyInference.Engine;
using HartsyInference.ModelAssets.SafeTensors;

namespace AudioLab.Server.Generation;

/// <summary>Builds the pinned Kokoro pipeline from explicit local files, outside the engine's automatic installation path.</summary>
internal sealed class KokoroSynthesizer : ISpeechSynthesizer
{
    /// <inheritdoc />
    public float[] Synthesize(KokoroFiles files, GenerateSpeech request, int maxFrames, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        MisakiLexicon lexicon = MisakiLexicon.FromFiles(files.Gold, files.Silver, files.British);
        EnglishG2P frontend = new(lexicon, files.Dictionary);
        string[] lines = request.Text.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        string phonemes = string.Join('\n', lines.Select(frontend.ToIpa));
        cancellationToken.ThrowIfCancellationRequested();
        KokoroPhonemeTokenizer tokenizer = KokoroPhonemeTokenizer.LoadFromConfig(files.Config);
        using KokoroVoicePack main = KokoroVoicePack.LoadFromFile(files.Main);
        using KokoroVoicePack? other = files.Blend is null ? null : KokoroVoicePack.LoadFromFile(files.Blend);
        float ratio = (float)(request.BlendWeight ?? 0.5);
        using KokoroVoicePack? blend = other is null ? null : KokoroVoicePack.WeightedMean("blend", [main, other], [1 - ratio, ratio]);
        using SafeTensorsLoader loader = new();
        loader.Load(files.Weights);
        using IBackend backend = BackendFactory.Create("cpu");
        using KokoroPipeline pipeline = Open(loader, tokenizer);
        List<float[]> parts = [];
        int frames = 0;
        foreach (string chunk in KokoroPhonemeChunker.Split(phonemes))
        {
            cancellationToken.ThrowIfCancellationRequested();
            // The voice-pack row is indexed by phoneme count, excluding the two padding tokens.
            int count = tokenizer.Encode(chunk).Length - 2;
            if (count <= 0)
            {
                continue;
            }
            using Tensor style = (blend ?? main).GetStyle(count);
            float[] samples = pipeline.SynthesizeFromStyle(backend, chunk, style, (float)(request.Speed ?? 1), cancellationToken);
            if (samples.Length > maxFrames - frames)
            {
                throw new InvalidDataException("The speech exceeds the audio budget.");
            }
            frames += samples.Length;
            parts.Add(samples);
        }
        if (parts.Count == 1)
        {
            return parts[0];
        }
        float[] joined = new float[frames];
        int offset = 0;
        foreach (float[] part in parts)
        {
            part.CopyTo(joined, offset);
            offset += part.Length;
        }
        return joined;
    }

    private static KokoroPipeline Open(SafeTensorsLoader loader, KokoroPhonemeTokenizer tokenizer)
    {
        KokoroConfig config = KokoroConfig.V1;
        Dictionary<string, Tensor> weights = loader.GetAllTensors();
        KokoroPlBert encoder = new(config);
        encoder.LoadWeights(weights);
        KokoroTextEncoder text = new(config);
        text.LoadWeights(weights);
        KokoroProsodyPredictor prosody = new(config);
        prosody.LoadWeights(weights);
        KokoroIStftNetDecoder decoder = new(config);
        decoder.LoadWeights(weights);
        return new KokoroPipeline(config, tokenizer, encoder, text, prosody, decoder);
    }
}
