using AudioLab.Core.Model;
using AudioLab.Server.Configuration;
using AudioLab.Server.Media;
using HartsyInference.Diffusion.Models.Denoisers;
using HartsyInference.Engine;
using HartsyInference.Engine.Registry;

namespace AudioLab.Server.Generation;

/// <summary>Checks for all four local weights without invoking the engine's download cache.</summary>
internal sealed class SoundCatalog(AudioLabOptions options)
{
    private const string Model = "stableaudio";
    private const string Repository = "FastVideo--stable-audio-open-small-Diffusers";
    private const string TextModel = "google-t5--t5-base";
    private const string Weights = "diffusion_pytorch_model.safetensors";

    private static readonly StableAudioDitConfig _config = StableAudioDitConfig.OpenSmall;

    internal static int Rate => _config.SampleRate;

    // Advertise hundredths that fit in the model window, so the engine never silently clamps the request.
    internal static double MaxSeconds => Math.Floor(100.0 * _config.MaxLatentTokens * _config.VaeDownsample / Rate) / 100;

    private StableAudioFiles Paths()
    {
        string audio = Directory.Exists(Path.Combine(options.ModelsRoot!, "Audio")) ? "Audio" : "audio";
        string music = Path.Combine(options.ModelsRoot!, audio, "music");
        string model = Path.Combine(music, Repository);
        return new StableAudioFiles(Path.Combine(model, "transformer", Weights), Path.Combine(model, "vae", Weights),
            Path.Combine(model, "conditioner", Weights), Path.Combine(music, TextModel, "model.safetensors"));
    }

    internal SoundInventory List()
    {
        string? setup = null;
        if (options.Door.Kind != DoorKind.Desktop)
        {
            setup = "Sound generation requires the desktop app.";
        }
        else if (ModelCatalog.Find(Model) is not { Modality: Modality.Music, Status: ModelStatus.Verified })
        {
            setup = "Stable Audio Open Small is unavailable in this engine.";
        }
        else if (string.IsNullOrWhiteSpace(options.ModelsRoot))
        {
            setup = "Set AudioLab:ModelsRoot to the folder containing Audio/music and restart AudioLab.";
        }
        else
        {
            StableAudioFiles files = Paths();
            if (!File.Exists(files.Transformer) || !File.Exists(files.Decoder) || !File.Exists(files.Conditioner))
            {
                setup = $"Under Audio/music/{Repository}, put {Weights} in each of transformer, vae and conditioner. Then refresh.";
            }
            else if (!File.Exists(files.Encoder))
            {
                setup = $"Place model.safetensors in Audio/music/{TextModel} and refresh.";
            }
        }
        return new SoundInventory(Model, MaxSeconds, setup);
    }

    internal StableAudioFiles Resolve(GenerateSound request)
    {
        SoundInventory model = List();
        if (request.Model != Model || model.Setup is not null)
        {
            throw new MediaRejectedException(model.Setup ?? "Choose an installed sound model.");
        }
        return Paths();
    }
}
