using System.Net;
using System.Net.Http.Json;
using AudioLab.Audio;
using AudioLab.Audio.Tests.Support;
using AudioLab.Core.Model;
using AudioLab.Server.Stems;
using HartsyInference.Engine.Registry;
using Microsoft.Extensions.DependencyInjection;
using static AudioLab.Server.Tests.ExportTestSupport;

namespace AudioLab.Server.Tests;

public sealed class StemServiceTests
{
    private static readonly StemRequest _karaoke = new("htdemucs", 0.25, 0.5, ["vocals", "instrumental"]);

    private sealed class Separator : IStemSeparator
    {
        public PcmAudio? Input { get; private set; }
        public Action? OnCall { get; init; }
        public bool Invalid { get; init; }

        public (float[] Left, float[] Right)[] Separate(string path, StemSeparatorInfo config, PcmAudio audio, CancellationToken cancellationToken)
        {
            Input = audio;
            OnCall?.Invoke();
            (float[] Left, float[] Right)[] result = new (float[], float[])[config.Sources.Count];
            for (int i = 0; i < config.Sources.Count; i++)
            {
                float sample = (i + 1) / 16f;
                result[i] = (Enumerable.Repeat(sample, audio.Frames).ToArray(), Enumerable.Repeat(-sample, audio.Frames).ToArray());
            }
            if (Invalid)
            {
                result[0].Left[0] = float.NaN;
            }
            return result;
        }
    }

    private static Task<RunningServer> StartAsync(TempFolder folder, Separator separator, int files = 12)
    {
        string target = Path.Combine(folder.Path, "Audio", "fx", "demucs");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "htdemucs.th"), "test");
        File.WriteAllText(Path.Combine(target, "htdemucs_6s.safetensors"), "test");
        Dictionary<string, string?> settings = new()
        {
            ["AudioLab:ModelsRoot"] = folder.Path,
            ["AudioLab:Media:MaxFilesPerUser"] = files.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        return RunningServer.StartAsync(settings, services => services.AddSingleton<IStemSeparator>(separator));
    }

    private static Task<HttpResponseMessage> PostAsync(RunningServer server, MediaSummary file, StemRequest request) =>
        server.Client.PostAsJsonAsync($"/api/media/{file.Id}/stems", request, MediaJsonContext.Default.StemRequest);

    private static Task<MediaSummary> SourceAsync(RunningServer server) =>
        UploadAsync(server, TestWav.Build(SampleEncoding.Pcm16, 1, 48000, 48000, (frame, _) => frame is >= 12000 and < 36000 ? 0.25 : -0.75));

    [Theory]
    [InlineData("htdemucs", 6)]
    [InlineData("htdemucs_6s", 17)]
    public async Task KaraokeUsesOnlyTheClipAndCombinesEveryNonVocalPart(string model, int sum)
    {
        using TempFolder folder = new();
        Separator separator = new();
        await using RunningServer server = await StartAsync(folder, separator);
        MediaSummary source = await SourceAsync(server);
        using HttpResponseMessage reply = await PostAsync(server, source, _karaoke with { Model = model });
        reply.EnsureSuccessStatusCode();
        StemFiles files = Assert.IsType<StemFiles>(await reply.Content.ReadFromJsonAsync(MediaJsonContext.Default.StemFiles));
        PcmAudio input = Assert.IsType<PcmAudio>(separator.Input);
        Assert.Equal((44100, 22050), (input.SampleRate, input.Frames));
        Assert.All(input.Channel(0).ToArray(), sample => Assert.InRange(sample, 0.20f, 0.30f));
        Assert.Equal(2, files.Files.Count);
        foreach ((string name, int units) in new[] { ("vocals", 4), ("instrumental", sum) })
        {
            MediaSummary saved = files.Files[name];
            Assert.Equal(0.5, saved.Duration);
            Assert.Equal(SampleEncoding.Float32, saved.Encoding);
            WavInfo audio = WavInfo.Parse(await server.Client.GetByteArrayAsync($"/api/media/{saved.Id}/content"));
            Assert.Equal(units / 16.0, audio.Sample(0, 0));
            Assert.Equal(-units / 16.0, audio.Sample(22049, 1));
        }
    }

    [Fact]
    public async Task InvalidOutputsOrMediaQuotaRefuseBeforeModelWork()
    {
        using TempFolder folder = new();
        Separator separator = new();
        await using RunningServer server = await StartAsync(folder, separator, files: 2);
        MediaSummary source = await SourceAsync(server);
        foreach (StemRequest bad in new[]
        {
            _karaoke with { Outputs = ["vocals", "vocals"] },
            _karaoke with { Outputs = ["drums", "instrumental"] },
            _karaoke with { Outputs = ["piano"] },
            _karaoke with { Model = "../htdemucs" },
            _karaoke with { Length = 2 },
        })
        {
            using HttpResponseMessage denied = await PostAsync(server, source, bad);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, denied.StatusCode);
        }
        using HttpResponseMessage quota = await PostAsync(server, source, _karaoke);
        Assert.Equal(HttpStatusCode.Conflict, quota.StatusCode);
        Assert.Null(separator.Input);
    }

    [Fact]
    public async Task FailedSecondOutputRemovesTheFirstFile()
    {
        using TempFolder folder = new();
        await using RunningServer server = await StartAsync(folder, new Separator { Invalid = true });
        MediaSummary source = await SourceAsync(server);
        using HttpResponseMessage reply = await PostAsync(server, source, _karaoke);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, reply.StatusCode);
        await OnlySourceAsync(server, source);
    }

    [Fact]
    public async Task CancellationHoldsTheSingleSlotUntilTheModelReturns()
    {
        using TempFolder folder = new();
        using CancellationTokenSource cancel = new();
        using ManualResetEventSlim release = new();
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Separator separator = new()
        {
            OnCall = () =>
            {
                entered.TrySetResult();
                Assert.True(release.Wait(TimeSpan.FromSeconds(20)));
            },
        };
        await using RunningServer server = await StartAsync(folder, separator);
        MediaSummary source = await SourceAsync(server);
        StemService service = server.Services.GetRequiredService<StemService>();
        Task first = service.RunAsync(UserId.Local, MediaId.From(source.Id), _karaoke, cancel.Token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await cancel.CancelAsync();
            using HttpResponseMessage busy = await PostAsync(server, source, _karaoke);
            Assert.Equal(HttpStatusCode.TooManyRequests, busy.StatusCode);
        }
        finally
        {
            release.Set();
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(TimeSpan.FromSeconds(10)));
        await OnlySourceAsync(server, source);
        using HttpResponseMessage next = await PostAsync(server, source, _karaoke with { Outputs = ["drums"] });
        next.EnsureSuccessStatusCode();
    }

    private static async Task OnlySourceAsync(RunningServer server, MediaSummary expected)
    {
        MediaListing? list = await server.Client.GetFromJsonAsync("/api/media", MediaJsonContext.Default.MediaListing);
        Assert.Equal(expected.Id, Assert.Single(list!.Files).Id);
    }
}
