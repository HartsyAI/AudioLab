using System.Net;
using System.Net.Http.Json;
using AudioLab.Audio.Tests.Support;
using AudioLab.Core.Model;
using AudioLab.Server.Generation;
using Microsoft.Extensions.DependencyInjection;
using static AudioLab.Server.Tests.ExportTestSupport;

namespace AudioLab.Server.Tests;

public sealed class SpeechGenerationTests
{
    private const string Endpoint = "/api/generation/speech";
    private static readonly GenerateSpeech _speech = new("kokoro", "Two short lines.\nOne voice.", "af_heart");

    private sealed class Synthesizer : ISpeechSynthesizer, IReferenceSpeech
    {
        public float[]? Reference { get; private set; }

        public float[] Synthesize(ChatterboxFiles files, string text, float[] reference, CancellationToken cancellationToken)
        {
            Assert.True(File.Exists(files.Text) && File.Exists(files.Flow) && File.Exists(files.Voice) && File.Exists(files.Tokenizer));
            Reference = reference;
            return Samples;
        }

        public GenerateSpeech? Received { get; private set; }
        public KokoroFiles? Paths { get; private set; }
        public float[] Samples { get; init; } = [0.125f, -0.125f, 0.5f, 0];

        public float[] Synthesize(KokoroFiles files, GenerateSpeech request, int maxFrames, CancellationToken cancellationToken)
        {
            Received = request;
            Paths = files;
            return Samples;
        }
    }

    private static Task<RunningServer> StartAsync(TempFolder folder, Synthesizer synth, bool shared = false)
    {
        string audio = Path.Combine(folder.Path, "Audio");
        string model = Path.Combine(audio, "tts", "hexgrad--Kokoro-82M");
        string voices = Path.Combine(model, "voices");
        Directory.CreateDirectory(voices);
        File.WriteAllText(Path.Combine(model, "config.json"), "fixture");
        File.WriteAllText(Path.Combine(model, "kokoro-82m.safetensors"), "fixture");
        foreach (string file in new[] { "af_heart.bin", "bf_emma.bin", "af_not_a_pack.bin", "af_sky.pt" })
        {
            File.WriteAllText(Path.Combine(voices, file), "fixture");
        }
        string[] dictionaries = ["misaki_us_gold.json", "misaki_us_silver.json", "cmudict.dict", "misaki_gb_gold.json", "misaki_gb_silver.json"];
        foreach (string file in dictionaries)
        {
            File.WriteAllText(Path.Combine(audio, file), "fixture");
        }
        Dictionary<string, string?> settings = shared ? Hosted() : [];
        settings["AudioLab:ModelsRoot"] = folder.Path;
        return RunningServer.StartAsync(settings, services => services.AddSingleton<ISpeechSynthesizer>(synth)
            .AddSingleton<IReferenceSpeech>(synth));
    }

    private static Task<HttpResponseMessage> SpeakAsync(RunningServer server, GenerateSpeech request) =>
        server.Client.PostAsJsonAsync(Endpoint, request, MediaJsonContext.Default.GenerateSpeech);

    [Fact]
    public async Task ReferenceSpeechChecksFilesAndUsesOnlyTheSelectedSourceInterval()
    {
        using TempFolder root = new();
        Synthesizer synth = new();
        await using RunningServer server = await StartAsync(root, synth);
        string folder = Path.Combine(root.Path, "Audio", "tts", "ResembleAI--chatterbox");
        Directory.CreateDirectory(folder);
        MediaSummary source = await UploadAsync(server, TestWav.Build(SampleEncoding.Pcm16, 2, 48000, 96000,
            (frame, channel) => frame is >= 24000 and < 72000 ? channel == 0 ? 0.25 : 0.75 : -1));
        SpeechReference excerpt = new(MediaId.From(source.Id), 0.5, 1);
        GenerateSpeech request = new("chatterbox", "Test sentence.", "clip", Reference: excerpt);
        foreach (string file in new[] { "t3_cfg.safetensors", "s3gen.safetensors", "ve.safetensors", "tokenizer.json" })
        {
            SpeechInventory? list = await server.Client.GetFromJsonAsync(Endpoint, MediaJsonContext.Default.SpeechInventory);
            Assert.Contains(file, list!.ReferenceSetup);
            using HttpResponseMessage missing = await SpeakAsync(server, request);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, missing.StatusCode);
            Assert.False(File.Exists(Path.Combine(folder, file)));
            File.WriteAllText(Path.Combine(folder, file), "fixture");
        }
        foreach (GenerateSpeech invalid in new[]
        {
            request with { Speed = 1 }, request with { BlendVoice = "af_heart" }, request with { Model = "kokoro" },
            request with { Reference = null }, request with { Reference = excerpt with { Length = 11 } },
            request with { Reference = excerpt with { Length = 0.5 } }, request with { Reference = excerpt with { Offset = 5 } },
        })
        {
            using HttpResponseMessage refused = await SpeakAsync(server, invalid);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        }
        using HttpResponseMessage unknown = await SpeakAsync(server, request with { Reference = excerpt with { Media = MediaId.From("missing") } });
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        MediaSummary silence = await UploadAsync(server, TestWav.Build(SampleEncoding.Pcm16, 1, 24000, 24000, (_, _) => 0));
        SpeechReference silent = new(MediaId.From(silence.Id), 0, 1);
        using HttpResponseMessage muted = await SpeakAsync(server, request with { Reference = silent });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, muted.StatusCode);
        Assert.Null(synth.Reference);
        using HttpResponseMessage result = await SpeakAsync(server, request);
        Assert.Equal(HttpStatusCode.Created, result.StatusCode);
        Assert.Null(synth.Received);
        Assert.Equal(24000, synth.Reference!.Length);
        Assert.Equal(0.5f, synth.Reference[12000], 3);
        Assert.All(synth.Reference, sample => Assert.True(sample > 0));
    }

    [Fact]
    public async Task DiscoveryIsReadOnlyAndRequiresAllPronunciationFilesForThePrimaryVoice()
    {
        using TempFolder root = new();
        Synthesizer synth = new();
        await using RunningServer server = await StartAsync(root, synth);
        SpeechInventory? first = await server.Client.GetFromJsonAsync(Endpoint, MediaJsonContext.Default.SpeechInventory);
        Assert.Null(first!.Setup);
        Assert.Equal([new SpeechVoice("af_heart", "en-US"), new SpeechVoice("bf_emma", "en-GB")], first.Voices);
        File.Delete(Path.Combine(root.Path, "Audio", "cmudict.dict"));
        SpeechInventory? second = await server.Client.GetFromJsonAsync(Endpoint, MediaJsonContext.Default.SpeechInventory);
        Assert.Equal("bf_emma", Assert.Single(second!.Voices).Id);
        using HttpResponseMessage bad = await SpeakAsync(server, _speech);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, bad.StatusCode);
        Assert.Null(synth.Received);
        Assert.False(File.Exists(Path.Combine(root.Path, "Audio", "cmudict.dict")));
    }

    [Fact]
    public async Task SecondaryVoiceOnlyNeedsItsPack()
    {
        using TempFolder root = new();
        Synthesizer synth = new();
        await using RunningServer server = await StartAsync(root, synth);
        File.Delete(Path.Combine(root.Path, "Audio", "misaki_gb_gold.json"));
        SpeechInventory? inventory = await server.Client.GetFromJsonAsync(Endpoint, MediaJsonContext.Default.SpeechInventory);
        Assert.Equal("af_heart", Assert.Single(inventory!.Voices).Id);
        Assert.Equal(["af_heart", "bf_emma"], inventory.BlendVoices.Select(pack => pack.Id));
        GenerateSpeech request = _speech with { BlendVoice = "bf_emma" };
        using HttpResponseMessage reply = await SpeakAsync(server, request);
        Assert.Equal(HttpStatusCode.Created, reply.StatusCode);
        Assert.False(synth.Paths!.British);
        Assert.Equal("bf_emma.bin", Path.GetFileName(synth.Paths.Blend));
        File.Delete(synth.Paths.Blend!);
        using HttpResponseMessage missing = await SpeakAsync(server, request);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, missing.StatusCode);
    }

    [Fact]
    public async Task SynthesizedSpeechGoesToMediaAtTheEngineRateWithTheRequestedBlend()
    {
        using TempFolder root = new();
        Synthesizer synth = new();
        await using RunningServer server = await StartAsync(root, synth);
        GenerateSpeech request = _speech with { Voice = "bf_emma", BlendVoice = "af_heart", Speed = 1.25, BlendWeight = 0.25 };
        using HttpResponseMessage reply = await SpeakAsync(server, request);
        Assert.Equal(HttpStatusCode.Created, reply.StatusCode);
        Assert.Equal(request, synth.Received);
        Assert.True(synth.Paths!.British);
        Assert.Null(synth.Paths.Dictionary);
        Assert.Equal("af_heart.bin", Path.GetFileName(synth.Paths.Blend));
        MediaSummary? saved = await reply.Content.ReadFromJsonAsync(MediaJsonContext.Default.MediaSummary);
        Assert.Equal("Speech bf_emma.wav", saved!.Name);
        WavInfo wav = WavInfo.Parse(await server.Client.GetByteArrayAsync($"/api/media/{saved.Id}/content"));
        Assert.Equal((24000, 2, synth.Samples.Length), (wav.Rate, wav.Channels, wav.Frames));
        Assert.Equal(0.125, wav.Sample(0, 0));
        Assert.Equal(-0.125, wav.Sample(1, 1));
    }

    [Fact]
    public async Task InvalidRequestsNeverReachTheRunner()
    {
        using TempFolder root = new();
        Synthesizer synth = new();
        await using RunningServer server = await StartAsync(root, synth);
        foreach (GenerateSpeech invalid in new[]
        {
            _speech with { Text = " " },
            _speech with { Text = new string('a', GenerateSpeech.MaxText + 1) },
            _speech with { Model = "other" },
            _speech with { Voice = "../af_heart" },
            _speech with { BlendVoice = "unavailable" },
            _speech with { BlendVoice = "bf_emma", BlendWeight = -0.1 },
            _speech with { BlendWeight = 0.5 },
            _speech with { Speed = 0 },
            _speech with { Speed = 4.01 },
        })
        {
            using HttpResponseMessage reply = await SpeakAsync(server, invalid);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, reply.StatusCode);
        }
        Assert.Null(synth.Received);
    }

    [Fact]
    public async Task SharedServersExposeNeitherVoicesNorSynthesis()
    {
        using TempFolder root = new();
        Synthesizer synth = new();
        await using RunningServer server = await StartAsync(root, synth, shared: true);
        using HttpRequestMessage get = Request(HttpMethod.Get, Endpoint, "alice");
        using HttpResponseMessage reply = await server.Client.SendAsync(get);
        SpeechInventory? list = await reply.Content.ReadFromJsonAsync(MediaJsonContext.Default.SpeechInventory);
        Assert.Empty(list!.Voices);
        Assert.Empty(list.BlendVoices);
        using JsonContent content = JsonContent.Create(_speech, MediaJsonContext.Default.GenerateSpeech);
        using HttpRequestMessage post = Request(HttpMethod.Post, Endpoint, "alice", content);
        using HttpResponseMessage denied = await server.Client.SendAsync(post);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Null(synth.Received);
    }

    [Fact]
    public async Task NonFiniteModelOutputCannotReachTheLibrary()
    {
        using TempFolder root = new();
        Synthesizer synth = new() { Samples = [float.NaN] };
        await using RunningServer server = await StartAsync(root, synth);
        using HttpResponseMessage reply = await SpeakAsync(server, _speech);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, reply.StatusCode);
        MediaListing? list = await server.Client.GetFromJsonAsync("/api/media", MediaJsonContext.Default.MediaListing);
        Assert.Empty(list!.Files);
    }
}
