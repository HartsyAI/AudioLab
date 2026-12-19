using AudioLab.Core.Model;
using AudioLab.Server.Configuration;
using AudioLab.Server.Media;
using HartsyInference.Engine;
using HartsyInference.Engine.Registry;

namespace AudioLab.Server.Generation;

/// <summary>Discovers supported English Kokoro voice packs and dictionaries without opening the inference engine.</summary>
internal sealed class SpeechCatalog(AudioLabOptions options)
{
    internal const string Model = "kokoro";

    private static readonly string[] _voices =
    [
        "af_heart", "af_alloy", "af_aoede", "af_bella", "af_jessica", "af_kore", "af_nicole", "af_nova", "af_river", "af_sarah", "af_sky",
        "am_adam", "am_echo", "am_eric", "am_fenrir", "am_liam", "am_michael", "am_onyx", "am_puck", "am_santa",
        "bf_alice", "bf_emma", "bf_isabella", "bf_lily", "bm_daniel", "bm_fable", "bm_george", "bm_lewis",
    ];

    private string Audio => Directory.Exists(Path.Combine(options.ModelsRoot!, "Audio"))
        ? Path.Combine(options.ModelsRoot!, "Audio") : Path.Combine(options.ModelsRoot!, "audio");

    private string Repository => Path.Combine(Audio, "tts", "hexgrad--Kokoro-82M");

    private string Config => Path.Combine(Repository, "config.json");

    private string Weights
    {
        get
        {
            const string FileName = "kokoro-82m.safetensors";
            string repack = Path.Combine(Audio, "tts", "Hartsy--kokoro-82m-safetensors", FileName);
            return File.Exists(repack) ? repack : Path.Combine(Repository, FileName);
        }
    }

    private string VoicePath(string voice) => Path.Combine(Repository, "voices", voice + ".bin");

    private KokoroFiles Paths(string voice, string? blend)
    {
        bool british = voice[0] == 'b';
        string prefix = british ? "misaki_gb_" : "misaki_us_";
        return new KokoroFiles(Config, Weights, VoicePath(voice), blend is null ? null : VoicePath(blend),
            Path.Combine(Audio, prefix + "gold.json"), Path.Combine(Audio, prefix + "silver.json"),
            british ? null : Path.Combine(Audio, "cmudict.dict"), british);
    }

    internal SpeechInventory List() => Kokoro() with { ReferenceSetup = ReferenceSetup() };

    private ChatterboxFiles ReferenceFiles()
    {
        string folder = Path.Combine(Audio, "tts", "ResembleAI--chatterbox");
        return new ChatterboxFiles(Path.Combine(folder, "t3_cfg.safetensors"), Path.Combine(folder, "s3gen.safetensors"),
            Path.Combine(folder, "ve.safetensors"), Path.Combine(folder, "tokenizer.json"));
    }

    private string? ReferenceSetup()
    {
        if (options.Door.Kind != DoorKind.Desktop)
        {
            return "Local speech generation requires the desktop app.";
        }
        if (ModelCatalog.Find("chatterbox") is not { Modality: Modality.Speech, Status: ModelStatus.Verified })
        {
            return "Chatterbox is unavailable in this engine.";
        }
        if (string.IsNullOrWhiteSpace(options.ModelsRoot))
        {
            return "Set AudioLab:ModelsRoot to the folder containing Audio/tts and restart AudioLab.";
        }
        ChatterboxFiles files = ReferenceFiles();
        foreach (string path in new[] { files.Text, files.Flow, files.Voice, files.Tokenizer })
        {
            if (!File.Exists(path))
            {
                return $"Place {Path.GetFileName(path)} in Audio/tts/ResembleAI--chatterbox and refresh.";
            }
        }
        return null;
    }

    internal ChatterboxFiles ResolveReference() =>
        ReferenceSetup() is { } setup ? throw new MediaRejectedException(setup) : ReferenceFiles();

    private SpeechInventory Kokoro()
    {
        if (options.Door.Kind != DoorKind.Desktop)
        {
            return new SpeechInventory(Model, [], "Local speech generation requires the desktop app.");
        }
        if (ModelCatalog.Find(Model) is not { Modality: Modality.Speech, Status: ModelStatus.Verified })
        {
            return new SpeechInventory(Model, [], "Speech generation is unavailable in this engine.");
        }
        if (string.IsNullOrWhiteSpace(options.ModelsRoot))
        {
            return new SpeechInventory(Model, [], "Set AudioLab:ModelsRoot to the folder containing Audio/tts and restart AudioLab.");
        }
        if (!File.Exists(Config) || !File.Exists(Weights))
        {
            return new SpeechInventory(Model, [], "Place config.json and kokoro-82m.safetensors in Audio/tts/hexgrad--Kokoro-82M, then refresh.");
        }
        List<SpeechVoice> voices = [];
        List<SpeechVoice> packs = [];
        foreach (string voice in _voices)
        {
            KokoroFiles files = Paths(voice, null);
            if (!File.Exists(files.Main))
            {
                continue;
            }
            SpeechVoice pack = new(voice, files.British ? "en-GB" : "en-US");
            packs.Add(pack);
            if (File.Exists(files.Gold) && File.Exists(files.Silver) && (files.Dictionary is null || File.Exists(files.Dictionary)))
            {
                voices.Add(pack);
            }
        }
        string? setup = voices.Count > 0 ? null : "Add an English .bin voice under Audio/tts/hexgrad--Kokoro-82M/voices. "
            + "In Audio, add misaki_us_gold.json, misaki_us_silver.json and cmudict.dict for US voices, "
            + "or misaki_gb_gold.json and misaki_gb_silver.json for UK voices.";
        return new SpeechInventory(Model, voices, setup) { BlendVoices = packs };
    }

    internal KokoroFiles Resolve(GenerateSpeech request)
    {
        SpeechInventory inventory = Kokoro();
        if (request.Model != Model || !inventory.Voices.Any(voice => voice.Id == request.Voice)
            || request.BlendVoice is { } blend && !inventory.BlendVoices.Any(voice => voice.Id == blend))
        {
            throw new MediaRejectedException(inventory.Setup ?? "Choose an installed model and voice.");
        }
        return Paths(request.Voice, request.BlendVoice);
    }
}
