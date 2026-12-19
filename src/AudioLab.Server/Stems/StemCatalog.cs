using AudioLab.Core.Model;
using AudioLab.Server.Configuration;
using HartsyInference.Audio.Models.Demucs;
using HartsyInference.Engine;
using HartsyInference.Engine.Registry;

namespace AudioLab.Server.Stems;

/// <summary>Discovers local Demucs checkpoints without opening the engine or invoking its automatic downloader.</summary>
internal sealed class StemCatalog(AudioLabOptions options)
{
    // The engine advertises the family. Only the two single-checkpoint configurations can run without an ensemble.
    private static readonly (string Id, HtDemucsConfig Config)[] _variants =
    [
        ("htdemucs", HtDemucsConfig.Htdemucs),
        ("htdemucs_6s", HtDemucsConfig.Htdemucs6s),
    ];

    internal StemModels List()
    {
        if (options.Door.Kind != DoorKind.Desktop)
        {
            return new StemModels(false, false, []);
        }
        bool configured = !string.IsNullOrWhiteSpace(options.ModelsRoot);
        List<StemModel> models = [];
        if (ModelCatalog.Find("demucs") is { Modality: Modality.Fx, Status: ModelStatus.Verified })
        {
            foreach ((string id, HtDemucsConfig config) in _variants)
            {
                models.Add(new StemModel(id, config.Sources, Checkpoint(id) is not null));
            }
        }
        return new StemModels(true, configured, models);
    }

    internal HtDemucsConfig? Configuration(string id) =>
        ModelCatalog.Find("demucs") is { Modality: Modality.Fx, Status: ModelStatus.Verified }
            ? _variants.FirstOrDefault(item => item.Id == id).Config
            : null;

    internal string? Checkpoint(string id)
    {
        if (options.Door.Kind != DoorKind.Desktop || string.IsNullOrWhiteSpace(options.ModelsRoot) || !_variants.Any(item => item.Id == id))
        {
            return null;
        }
        string audio = Path.Combine(options.ModelsRoot, "Audio");
        if (!Directory.Exists(audio))
        {
            audio = Path.Combine(options.ModelsRoot, "audio");
        }
        string prefix = Path.Combine(audio, "fx", "demucs", id);
        foreach (string suffix in new[] { ".th", ".safetensors" })
        {
            string path = prefix + suffix;
            if (File.Exists(path))
            {
                return path;
            }
        }
        return null;
    }
}
