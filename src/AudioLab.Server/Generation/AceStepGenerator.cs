using System.Globalization;
using AudioLab.Core.Model;
using HartsyInference.Audio.Frontends;
using HartsyInference.Audio.Models.Codecs.Oobleck;
using HartsyInference.Core.Backends;
using HartsyInference.Core.Tensors;
using HartsyInference.Diffusion.Models.Denoisers;
using HartsyInference.Diffusion.Models.Music;
using HartsyInference.Diffusion.Models.TextEncoders;
using HartsyInference.Diffusion.Pipelines;
using HartsyInference.Diffusion.Utilities;
using HartsyInference.Engine;
using HartsyInference.ModelAssets.SafeTensors;

namespace AudioLab.Server.Generation;

/// <summary>Local ACE-Step 1.5 Turbo. The engine's general music loader fetches missing assets, so open the three files directly.</summary>
internal sealed class AceStepGenerator : ISoundGenerator<AceStepFiles>
{
    private const int End = 151643;

    /// <inheritdoc />
    public (float[] Left, float[] Right) Generate(AceStepFiles files, GenerateSound request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AceStep15Config config = new();
        using IBackend backend = BackendFactory.Create("cpu");
        (Tensor text, Tensor lyrics) = Encode(backend, files.Encoder, config, request, cancellationToken);
        using Tensor caption = text;
        using Tensor words = lyrics;
        using Weights model = new();
        model.Load(files.Transformer, true, cancellationToken);
        using AceStep15Dit dit = new(config);
        dit.LoadWeights(model.Values);
        AceStep15ConditionEncoder conditions = new(config.EncoderVariant());
        conditions.LoadWeights(model.Values);
        using Weights decoder = new();
        decoder.Load(files.Decoder, false, cancellationToken);
        OobleckVae vae = new(OobleckConfig.AceStep15);
        vae.LoadWeights(decoder.Values);
        using AceStepPipeline15 pipeline = new(backend, dit, conditions, vae, config);
        AceStep15GenerateOptions options = new() { Seed = request.Seed, InferSteps = request.Steps };
        cancellationToken.ThrowIfCancellationRequested();
        (float[] left, float[] right, int rate, int _) = pipeline.Generate(caption, words, Cover(request.Duration, config), options,
            editPlan: null, cancel: cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        int samples = (int)(request.Duration * config.SampleRate);
        if (rate != config.SampleRate || left.Length < samples || right.Length < samples)
        {
            throw new InvalidDataException("ACE-Step returned incomplete audio.");
        }
        Array.Resize(ref left, samples);
        Array.Resize(ref right, samples);
        return (left, right);
    }

    // The decoder emits complete latent patches and rounds its input to the nearest frame.
    internal static double Cover(double seconds, AceStep15Config config) => Math.Ceiling(seconds * config.LatentRate) / config.LatentRate;

    internal static (string Caption, string Lyrics) Prompts(GenerateSound request)
    {
        string bpm = request.Bpm?.ToString(CultureInfo.InvariantCulture) ?? "N/A";
        string meter = request.BeatsPerBar?.ToString(CultureInfo.InvariantCulture) ?? "N/A";
        string caption = "# Instruction\nFill the audio semantic mask based on the given conditions:\n\n"
            + $"# Caption\n{request.Prompt}\n\n# Metas\n- bpm: {bpm}\n- timesignature: {meter}\n"
            + $"- keyscale: N/A\n- duration: {(int)request.Duration} seconds\n";
        string lyrics = string.IsNullOrWhiteSpace(request.Lyrics) ? "[Instrumental]" : request.Lyrics;
        return (caption, $"# Languages\nen\n\n# Lyric\n{lyrics}");
    }

    internal static int[] Tokens(string content, bool caption) =>
        [.. AudioTextFrontend.Qwen3Ids(content), End, .. caption ? AudioTextFrontend.Qwen3Ids("\n") : Array.Empty<int>(), End];

    private static (Tensor Text, Tensor Lyrics) Encode(IBackend backend, string path, AceStep15Config config,
        GenerateSound request, CancellationToken token)
    {
        (string description, string lyrics) = Prompts(request);
        int[] text = Tokens(description, true);
        int[] words = Tokens(lyrics, false);
        using Weights weights = new();
        weights.Load(path, false, token);
        using LlamaStyleEncoder encoder = new(LlamaStyleEncoderConfig.Qwen3_Embedding_0_6B);
        encoder.LoadWeights(weights.Values);
        token.ThrowIfCancellationRequested();
        using Tensor batch = encoder.Encode(backend, [text]);
        using Tensor embeddings = encoder.LookupEmbeddings(words);
        backend.Sync();
        backend.FreeWeights(encoder.EnumerateWeights());
        Tensor caption = CfgHelper.SliceBatchElement(batch, 0, text.Length, config.TextHiddenDim);
        try
        {
            return (caption, CfgHelper.SliceBatchElement(embeddings, 0, words.Length, config.TextHiddenDim));
        }
        catch
        {
            caption.Dispose();
            throw;
        }
    }

    private sealed class Weights : IDisposable
    {
        private readonly SafeTensorsLoader _loader = new();
        internal Dictionary<string, Tensor> Values { get; } = [];

        internal void Load(string path, bool transformer, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            _loader.Load(path);
            foreach (string name in _loader.Descriptors.Keys)
            {
                token.ThrowIfCancellationRequested();
                string key = transformer && name.StartsWith("model.", StringComparison.Ordinal) ? name[6..] : name;
                Tensor tensor = _loader.GetTensor(name);
                if (tensor.DType == DType.F32)
                {
                    Values.Add(key, tensor);
                    continue;
                }
                using (tensor)
                {
                    if (tensor.DType != DType.F16 && tensor.DType != DType.BF16)
                    {
                        throw new InvalidDataException("Expected floating point ACE-Step weights.");
                    }
                    Values.Add(key, tensor.CastTo(DType.F32));
                }
            }
        }

        /// <inheritdoc />
        public void Dispose()
        {
            foreach (Tensor tensor in Values.Values)
            {
                tensor.Dispose();
            }
            _loader.Dispose();
        }
    }
}
