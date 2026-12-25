using AudioLab.Core.Model;
using AudioLab.Server.Configuration;
using HartsyInference.Engine;
using HartsyInference.Engine.Registry;

namespace AudioLab.Server.Stems;

/// <summary>Lists the engine's separation capabilities without loading or downloading a model.</summary>
internal sealed class StemCatalog(AudioLabOptions options)
{
    /// <summary>Returns the desktop inventory in decoder order. A hosted server never probes local files.</summary>
    internal StemModels List()
    {
        if (options.Door.Kind != DoorKind.Desktop)
        {
            return new StemModels(false, false, []);
        }
        bool configured = !string.IsNullOrWhiteSpace(options.ModelsRoot);
        List<StemModel> models = [];
        foreach (StemSeparatorInfo model in ModelCatalog.StemSeparators.Where(IsVerified))
        {
            string hint = $"Audio/fx/{model.Family}/{string.Join(" or ", model.CheckpointFiles)}";
            string? licence = ModelCatalog.Find(model.Family)?.Licence;
            models.Add(new StemModel(model.Id, model.Sources, Checkpoint(model.Id) is not null, hint, licence, AutomaticDevice(model)));
        }
        return new StemModels(true, configured, models);
    }

    /// <summary>Only device-capable separators use the engine's automatic backend selection.</summary>
    internal static bool AutomaticDevice(StemSeparatorInfo model) =>
        ModelCatalog.Find(model.Family)?.Features.HasFlag(CatalogFeatures.LocalDeviceSeparator) == true;

    /// <summary>Matches an exact engine variant before using any checkpoint path.</summary>
    internal static StemSeparatorInfo? Configuration(string id) =>
        ModelCatalog.StemSeparators.FirstOrDefault(model => model.Id == id && IsVerified(model));

    /// <summary>Finds an installed checkpoint from engine-owned names without enabling downloads.</summary>
    internal string? Checkpoint(string id)
    {
        if (options.Door.Kind != DoorKind.Desktop || string.IsNullOrWhiteSpace(options.ModelsRoot)
            || Configuration(id) is not { } model)
        {
            return null;
        }
        string audio = Path.Combine(options.ModelsRoot, "Audio");
        if (!Directory.Exists(audio))
        {
            audio = Path.Combine(options.ModelsRoot, "audio");
        }
        foreach (string file in model.CheckpointFiles)
        {
            string path = Path.Combine(audio, "fx", model.Family, file);
            if (File.Exists(path))
            {
                return path;
            }
        }
        return null;
    }

    private static bool IsVerified(StemSeparatorInfo model) =>
        ModelCatalog.Find(model.Family) is { Modality: Modality.Fx, Status: ModelStatus.Verified };
}
