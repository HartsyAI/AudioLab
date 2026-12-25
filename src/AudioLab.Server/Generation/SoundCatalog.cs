using AudioLab.Core.Model;
using AudioLab.Server.Configuration;
using AudioLab.Server.Media;
using HartsyInference.Audio.Models.Music;
using HartsyInference.Diffusion.Models.Denoisers;
using HartsyInference.Engine;
using HartsyInference.Engine.Registry;

namespace AudioLab.Server.Generation;

/// <summary>Checks the local checkpoints of each verified sound engine without accessing the download cache.</summary>
internal sealed class SoundCatalog(AudioLabOptions options)
{
    private const string Repository = "FastVideo--stable-audio-open-small-Diffusers";
    private const string TextModel = "google-t5--t5-base";
    private const string Weights = "diffusion_pytorch_model.safetensors";

    private static readonly StableAudioDitConfig _config = StableAudioDitConfig.OpenSmall;

    // Keep advertised hundredths inside the engine's latent window.
    private static readonly double _maxSeconds = Math.Floor(100.0 * _config.MaxLatentTokens * _config.VaeDownsample / _config.SampleRate) / 100;

    /// <summary>Reports the installed engine's validation status for sound models only.</summary>
    internal Func<string, ModelStatus?> Status { get; init; } = static id =>
        ModelCatalog.Find(id) is { Modality: Modality.Music } model ? model.Status : null;

    private string MusicRoot
    {
        get
        {
            string audio = Directory.Exists(Path.Combine(options.ModelsRoot!, "Audio")) ? "Audio" : "audio";
            return Path.Combine(options.ModelsRoot!, audio, "music");
        }
    }

    /// <summary>Lists installation status separately for each engine.</summary>
    internal SoundInventory[] List() => [Describe("stableaudio"), Describe("musicgen"), Describe("audiogen"), Describe("acestep")];

    /// <summary>Turbo 2B and its two local companion models.</summary>
    internal AceStepFiles AceFiles() => new(
        Path.Combine(MusicRoot, "acestep", "acestep-v15-turbo.safetensors"),
        Path.Combine(MusicRoot, "Comfy-Org--ace_step_1.5_ComfyUI_files", "split_files", "vae", "ace_1.5_vae.safetensors"),
        Path.Combine(MusicRoot, "Qwen--Qwen3-Embedding-0.6B", "model.safetensors"));

    /// <summary>The Stable Audio checkpoints and their T5 encoder.</summary>
    internal StableAudioFiles StableFiles()
    {
        string music = MusicRoot;
        string model = Path.Combine(music, Repository);
        return new StableAudioFiles(Path.Combine(model, "transformer", Weights), Path.Combine(model, "vae", Weights),
            Path.Combine(model, "conditioner", Weights), Path.Combine(music, TextModel, "model.safetensors"));
    }

    /// <summary>The combined MusicGen checkpoint or separate AudioGen files.</summary>
    internal AudioCraftFiles CraftFiles(string id)
    {
        string music = MusicRoot;
        if (id == "musicgen")
        {
            string combined = Path.Combine(music, "facebook--musicgen-small", "model.safetensors");
            return new AudioCraftFiles(combined, combined, combined);
        }
        string model = Path.Combine(music, "facebook--audiogen-medium");
        return new AudioCraftFiles(Path.Combine(model, "state_dict.bin"), Path.Combine(model, "compression_state_dict.bin"),
            Path.Combine(music, "google-t5--t5-large", "pytorch_model.bin"));
    }

    /// <summary>The selected engine's limits and any missing files.</summary>
    internal SoundInventory Describe(string id)
    {
        (string name, int rate, double seconds) = id switch
        {
            "musicgen" => ("MusicGen Small", MusicGenConfig.Small.CodecSampleRate, 30d),
            "acestep" => ("ACE-Step 1.5 Turbo", 48000, 30d),
            "audiogen" => ("AudioGen Medium", MusicGenConfig.AudioGen.CodecSampleRate, 30d),
            "stableaudio" => ("Stable Audio Open Small", _config.SampleRate, _maxSeconds),
            _ => throw new MediaRejectedException("Choose an installed sound model."),
        };
        ModelStatus? status = Status(id);
        string? setup = options.Door.Kind != DoorKind.Desktop ? "Sound generation requires the desktop app."
            : status == ModelStatus.ValidationPending ? $"{name} is awaiting validation in this engine."
            : status != ModelStatus.Verified ? $"{name} is unavailable in this engine."
            : string.IsNullOrWhiteSpace(options.ModelsRoot) ? "Set AudioLab:ModelsRoot to the folder containing Audio/music and restart AudioLab."
            : Missing(id);
        return new SoundInventory(id, name, rate, seconds, setup);
    }

    private string? Missing(string id)
    {
        if (id == "stableaudio")
        {
            StableAudioFiles files = StableFiles();
            if (!File.Exists(files.Transformer) || !File.Exists(files.Decoder) || !File.Exists(files.Conditioner))
            {
                return $"Under Audio/music/{Repository}, put {Weights} in each of transformer, vae and conditioner. Then refresh.";
            }
            return !File.Exists(files.Encoder) ? $"Place model.safetensors in Audio/music/{TextModel} and refresh." : null;
        }
        return id == "acestep" ? MissingAce(AceFiles()) : MissingCraft(CraftFiles(id));
    }

    private string? MissingAce(AceStepFiles parts) => MissingFiles([parts.Transformer, parts.Decoder, parts.Encoder]);

    private string? MissingCraft(AudioCraftFiles parts) => MissingFiles([parts.Decoder, parts.Codec, parts.Encoder]);

    private string? MissingFiles(string[] paths)
    {
        foreach (string file in paths.Distinct())
        {
            if (!File.Exists(file))
            {
                string folder = Path.GetRelativePath(MusicRoot, Path.GetDirectoryName(file)!).Replace(Path.DirectorySeparatorChar, '/');
                return $"Place {Path.GetFileName(file)} in Audio/music/{folder} and refresh.";
            }
        }
        return null;
    }
}
