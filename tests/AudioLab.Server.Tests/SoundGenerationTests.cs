using System.Net;
using System.Net.Http.Json;
using AudioLab.Core.Model;
using AudioLab.Server.Configuration;
using AudioLab.Server.Generation;
using HartsyInference.Diffusion.Models.Denoisers;
using HartsyInference.Engine;
using Microsoft.Extensions.DependencyInjection;
using static AudioLab.Server.Tests.ExportTestSupport;

namespace AudioLab.Server.Tests;

public sealed class SoundGenerationTests
{
    private const string Endpoint = "/api/generation/sound";
    private static readonly GenerateSound _sound = new("stableaudio", "Falling rain, distant thunder", 1.25, Steps: 6, Seed: 42);

    private sealed class Generator : ISoundGenerator<StableAudioFiles>, ISoundGenerator<AudioCraftFiles>, ISoundGenerator<AceStepFiles>
    {
        public GenerateSound? Received { get; private set; }
        public bool Short { get; init; }
        public ManualResetEventSlim? Block { get; init; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public (float[] Left, float[] Right) Generate(AceStepFiles files, GenerateSound request, CancellationToken cancellationToken)
        {
            Assert.True(File.Exists(files.Transformer) && File.Exists(files.Decoder) && File.Exists(files.Encoder));
            Received = request;
            int frames = (int)(request.Duration * 48000);
            return (new float[frames], new float[frames]);
        }

        public (float[] Left, float[] Right) Generate(AudioCraftFiles files, GenerateSound request, CancellationToken cancellationToken)
        {
            Assert.True(File.Exists(files.Decoder) && File.Exists(files.Encoder) && File.Exists(files.Codec));
            Received = request;
            int frames = (int)(request.Duration * (request.Model == "musicgen" ? 32000 : 16000));
            float[] mono = new float[frames];
            mono[0] = -0.75f;
            return (mono, mono);
        }

        public (float[] Left, float[] Right) Generate(StableAudioFiles files, GenerateSound request, CancellationToken cancellationToken)
        {
            Received = request;
            Started.TrySetResult();
            Block?.Wait(TimeSpan.FromSeconds(20));
            int frames = (int)(request.Duration * 44100);
            float[] left = new float[frames];
            float[] right = new float[Short ? frames - 1 : frames];
            left[0] = 0.25f;
            right[0] = -0.5f;
            return (left, right);
        }
    }

    private static string Encoder(TempFolder root) => Path.Combine(root.Path, "Audio", "music", "google-t5--t5-base", "model.safetensors");

    private static Task<RunningServer> StartAsync(TempFolder root, Generator generator, Dictionary<string, string?>? settings = null,
        ModelStatus status = ModelStatus.Verified)
    {
        foreach (string part in new[] { "vae", "transformer", "conditioner" })
        {
            string dir = Path.Combine(root.Path, "Audio", "music", "FastVideo--stable-audio-open-small-Diffusers", part);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "diffusion_pytorch_model.safetensors"), "fixture");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Encoder(root))!);
        File.WriteAllText(Encoder(root), "fixture");
        settings ??= [];
        settings["AudioLab:ModelsRoot"] = root.Path;
        return RunningServer.StartAsync(settings, services => services.AddSingleton<ISoundGenerator<StableAudioFiles>>(generator)
            .AddSingleton<ISoundGenerator<AudioCraftFiles>>(generator)
            .AddSingleton<ISoundGenerator<AceStepFiles>>(generator)
            .AddSingleton(provider => new SoundCatalog(provider.GetRequiredService<AudioLabOptions>()) { Status = _ => status }));
    }

    private static Task<HttpResponseMessage> RunAsync(RunningServer server, GenerateSound request, CancellationToken token = default) =>
        server.Client.PostAsJsonAsync(Endpoint, request, MediaJsonContext.Default.GenerateSound, token);

    [Fact]
    public async Task TurboRequiresAllFilesAndPreservesSeparateLyricsAndMeter()
    {
        using TempFolder root = new();
        Generator generator = new();
        await using RunningServer server = await StartAsync(root, generator);
        GenerateSound song = new("acestep", "Quiet folk", 1.291, 20, 0, "Sing again", 102, 3);
        foreach (string file in new[]
        {
            "acestep/acestep-v15-turbo.safetensors",
            "Comfy-Org--ace_step_1.5_ComfyUI_files/split_files/vae/ace_1.5_vae.safetensors",
            "Qwen--Qwen3-Embedding-0.6B/model.safetensors",
        })
        {
            using HttpResponseMessage missing = await RunAsync(server, song);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, missing.StatusCode);
            Assert.Contains(Path.GetFileName(file), await missing.Content.ReadAsStringAsync());
            string path = Path.Combine(root.Path, "Audio", "music", file);
            Assert.False(File.Exists(path));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "fixture");
        }
        foreach (GenerateSound invalid in new[]
        {
            song with { Steps = 21 }, song with { BeatsPerBar = 7 }, song with { Bpm = 0 },
            song with { Lyrics = new string('x', GenerateSound.MaxPrompt + 1) },
            _sound with { Lyrics = "Silent" }, _sound with { Bpm = 93 }, _sound with { BeatsPerBar = 4 },
        })
        {
            using HttpResponseMessage refused = await RunAsync(server, invalid);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        }
        Assert.Null(generator.Received);
        using HttpResponseMessage reply = await RunAsync(server, song);
        Assert.Equal(HttpStatusCode.Created, reply.StatusCode);
        Assert.Equal(song, generator.Received);
        MediaSummary? saved = await reply.Content.ReadFromJsonAsync(MediaJsonContext.Default.MediaSummary);
        WavInfo wav = WavInfo.Parse(await server.Client.GetByteArrayAsync($"/api/media/{saved!.Id}/content"));
        Assert.Equal((48000, 2, (int)(song.Duration * 48000)), (wav.Rate, wav.Channels, wav.Frames));
    }

    [Fact]
    public void TurboUsesEmbeddedQwenTokensAndCoversTheLastPartialPatch()
    {
        GenerateSound song = new("acestep", "Folk", 1.281, Lyrics: "Sing again", Bpm: 102, BeatsPerBar: 3);
        (string caption, string lyrics) = AceStepGenerator.Prompts(song);
        Assert.Contains("Folk", caption);
        Assert.DoesNotContain("Sing again", caption);
        Assert.Contains("- bpm: 102\n- timesignature: 3\n", caption);
        Assert.EndsWith("Sing again", lyrics);
        Assert.EndsWith("[Instrumental]", AceStepGenerator.Prompts(song with { Lyrics = null }).Lyrics);
        Assert.Equal(151643, AceStepGenerator.Tokens(caption, true)[^1]);
        Assert.Equal(new[] { 151643, 151643 }, AceStepGenerator.Tokens(lyrics, false)[^2..]);
        AceStep15Config config = new();
        int frames = config.FrameCount(AceStepGenerator.Cover(song.Duration, config));
        Assert.True(frames * config.SamplesPerLatent >= song.Duration * config.SampleRate);
    }

    [Theory]
    [InlineData("musicgen", 32000)]
    [InlineData("audiogen", 16000)]
    public async Task ALocalCodecUsesItsOwnRateAndDoesNotAcceptDiffusionSteps(string id, int rate)
    {
        using TempFolder root = new();
        Generator generator = new();
        await using RunningServer server = await StartAsync(root, generator);
        GenerateSound request = new(id, "Night train", 1.251, Seed: 0);
        string[] files = id == "musicgen" ? ["facebook--musicgen-small/model.safetensors"]
            : [
                "facebook--audiogen-medium/state_dict.bin",
                "facebook--audiogen-medium/compression_state_dict.bin",
                "google-t5--t5-large/pytorch_model.bin",
            ];
        foreach (string file in files)
        {
            using HttpResponseMessage missing = await RunAsync(server, request);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, missing.StatusCode);
            Assert.Contains(Path.GetFileName(file), await missing.Content.ReadAsStringAsync());
            string path = Path.Combine(root.Path, "Audio", "music", file);
            Assert.False(File.Exists(path));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "fixture");
        }
        SoundInventory[]? models = await server.Client.GetFromJsonAsync(Endpoint, MediaJsonContext.Default.SoundInventoryArray);
        SoundInventory model = Assert.Single(models!, candidate => candidate.Model == id);
        Assert.Equal(30, model.MaxSeconds);
        Assert.Equal(rate, model.Rate);
        Assert.Null(model.Setup);
        using HttpResponseMessage steps = await RunAsync(server, request with { Steps = 8 });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, steps.StatusCode);
        using HttpResponseMessage longClip = await RunAsync(server, request with { Duration = 30.01 });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, longClip.StatusCode);
        Assert.Null(generator.Received);
        using HttpResponseMessage reply = await RunAsync(server, request);
        Assert.Equal(HttpStatusCode.Created, reply.StatusCode);
        Assert.Equal(request, generator.Received);
        MediaSummary? saved = await reply.Content.ReadFromJsonAsync(MediaJsonContext.Default.MediaSummary);
        WavInfo wav = WavInfo.Parse(await server.Client.GetByteArrayAsync($"/api/media/{saved!.Id}/content"));
        Assert.Equal((rate, 2, (int)(request.Duration * rate)), (wav.Rate, wav.Channels, wav.Frames));
        Assert.Equal(-0.75, wav.Sample(0, 0));
        Assert.Equal(wav.Sample(0, 0), wav.Sample(0, 1));
    }

    [Fact]
    public async Task LocalPipelineKeepsDurationChannelOrderAndEngineOptions()
    {
        using TempFolder root = new();
        Generator generator = new();
        await using RunningServer server = await StartAsync(root, generator);
        SoundInventory[]? list = await server.Client.GetFromJsonAsync(Endpoint, MediaJsonContext.Default.SoundInventoryArray);
        Assert.Contains(new SoundInventory("stableaudio", "Stable Audio Open Small", 44100, 11.88, null), list!);
        using HttpResponseMessage reply = await RunAsync(server, _sound);
        Assert.Equal(HttpStatusCode.Created, reply.StatusCode);
        Assert.Equal(_sound, generator.Received);
        MediaSummary? saved = await reply.Content.ReadFromJsonAsync(MediaJsonContext.Default.MediaSummary);
        WavInfo wav = WavInfo.Parse(await server.Client.GetByteArrayAsync($"/api/media/{saved!.Id}/content"));
        Assert.Equal((44100, 2, 55125), (wav.Rate, wav.Channels, wav.Frames));
        Assert.Equal(0.25, wav.Sample(0, 0));
        Assert.Equal(-0.5, wav.Sample(0, 1));
    }

    [Fact]
    public async Task PendingValidationBlocksGenerationEvenWithAllFilesInstalled()
    {
        using TempFolder root = new();
        Generator generator = new();
        await using RunningServer server = await StartAsync(root, generator, status: ModelStatus.ValidationPending);
        SoundInventory[]? list = await server.Client.GetFromJsonAsync(Endpoint, MediaJsonContext.Default.SoundInventoryArray);
        Assert.Contains("awaiting validation", list!.Single(model => model.Model == _sound.Model).Setup);
        using HttpResponseMessage reply = await RunAsync(server, _sound);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, reply.StatusCode);
        Assert.Null(generator.Received);
    }

    [Fact]
    public async Task MissingEncoderIsReportedAndNeverFetched()
    {
        using TempFolder root = new();
        Generator generator = new();
        await using RunningServer server = await StartAsync(root, generator);
        File.Delete(Encoder(root));
        SoundInventory[]? list = await server.Client.GetFromJsonAsync(Endpoint, MediaJsonContext.Default.SoundInventoryArray);
        Assert.Contains("google-t5--t5-base", list!.Single(model => model.Model == "stableaudio").Setup);
        using HttpResponseMessage reply = await RunAsync(server, _sound);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, reply.StatusCode);
        Assert.Null(generator.Received);
        Assert.False(File.Exists(Encoder(root)));
    }

    [Fact]
    public async Task InvalidChoicesAndSpaceLimitsAreCheckedBeforeGeneration()
    {
        using TempFolder root = new();
        Generator generator = new();
        Dictionary<string, string?> settings = new() { ["AudioLab:Media:MaxUploadBytes"] = "32768" };
        await using RunningServer server = await StartAsync(root, generator, settings);
        foreach (GenerateSound invalid in new[]
        {
            _sound with { Prompt = " " },
            _sound with { Prompt = new string('s', GenerateSound.MaxPrompt + 1) },
            _sound with { Steps = 101 },
            _sound with { Steps = 0 },
            _sound with { Seed = -1 },
            _sound with { Duration = 0.99 },
            _sound with { Duration = 11.89 },
        })
        {
            using HttpResponseMessage reply = await RunAsync(server, invalid);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, reply.StatusCode);
        }
        using HttpResponseMessage full = await RunAsync(server, _sound);
        Assert.Equal(HttpStatusCode.Conflict, full.StatusCode);
        Assert.Null(generator.Received);
    }

    [Fact]
    public async Task UnknownModelsAndIncompleteRendersSaveNothing()
    {
        using TempFolder root = new();
        Generator generator = new() { Short = true };
        await using RunningServer server = await StartAsync(root, generator);
        using HttpResponseMessage bad = await RunAsync(server, _sound with { Model = "other" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, bad.StatusCode);
        Assert.Null(generator.Received);
        using HttpResponseMessage reply = await RunAsync(server, _sound);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, reply.StatusCode);
        MediaListing? list = await server.Client.GetFromJsonAsync("/api/media", MediaJsonContext.Default.MediaListing);
        Assert.Empty(list!.Files);
    }

    [Fact]
    public async Task SharedServerCannotStartLocalGeneration()
    {
        using TempFolder root = new();
        Generator generator = new();
        await using RunningServer server = await StartAsync(root, generator, Hosted());
        using HttpRequestMessage get = Request(HttpMethod.Get, Endpoint, "alice");
        using HttpResponseMessage reply = await server.Client.SendAsync(get);
        SoundInventory[]? list = await reply.Content.ReadFromJsonAsync(MediaJsonContext.Default.SoundInventoryArray);
        Assert.All(list!, model => Assert.Contains("desktop", model.Setup));
        using JsonContent content = JsonContent.Create(_sound, MediaJsonContext.Default.GenerateSound);
        using HttpRequestMessage post = Request(HttpMethod.Post, Endpoint, "alice", content);
        using HttpResponseMessage denied = await server.Client.SendAsync(post);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Null(generator.Received);
    }

    [Fact]
    public async Task CancellationHoldsTheSlotUntilNativeWorkReturns()
    {
        using TempFolder root = new();
        using ManualResetEventSlim release = new();
        Generator generator = new() { Block = release };
        await using RunningServer server = await StartAsync(root, generator);
        using CancellationTokenSource stop = new();
        Task<HttpResponseMessage> first = RunAsync(server, _sound, stop.Token);
        try
        {
            await generator.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
            GenerateSpeech speech = new("kokoro", "Other job", "af_heart");
            using HttpResponseMessage busy = await server.Client.PostAsJsonAsync(
                "/api/generation/speech", speech, MediaJsonContext.Default.GenerateSpeech);
            Assert.Equal(HttpStatusCode.TooManyRequests, busy.StatusCode);
        }
        finally
        {
            release.Set();
        }
    }
}
