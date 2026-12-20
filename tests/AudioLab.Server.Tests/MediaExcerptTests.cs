using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using AudioLab.Audio.Tests.Support;
using AudioLab.Audio.Wav;
using AudioLab.Core.Model;

namespace AudioLab.Server.Tests;

public sealed class MediaExcerptTests
{
    [Theory]
    [InlineData(SampleEncoding.Pcm16, 2)]
    [InlineData(SampleEncoding.Pcm24, 1)]
    [InlineData(SampleEncoding.Pcm32, 1)]
    [InlineData(SampleEncoding.Float32, 2)]
    public async Task AnExcerptPreservesExactFramesAndLeavesSourceAlone(SampleEncoding encoding, int channels)
    {
        await using RunningServer server = await RunningServer.StartAsync();
        byte[] wav = TestWav.Build(encoding, channels, 48000, 4800, (i, ch) => (ch == 0 ? 1 : -1) * (i / 5000.0));
        MediaSummary original = await UploadAsync(server, wav);
        const int Count = 1001;
        string length = FormattableString.Invariant($"{Count / 48000.0:R}");
        string url = $"/api/media/{original.Id}/excerpt?offset=0.025&length={length}&name=Hit.wav";
        using HttpResponseMessage response = await server.Client.PostAsync(url, null);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        MediaSummary saved = (await response.Content.ReadFromJsonAsync(MediaJsonContext.Default.MediaSummary))!;
        Assert.NotEqual(original.Id, saved.Id);
        Assert.Equal("Hit.wav", saved.Name);
        byte[] bytes = await server.Client.GetByteArrayAsync($"/api/media/{saved.Id}/content");
        using MemoryStream source = new(wav);
        using MemoryStream sample = new(bytes);
        WavHeader before = WavReader.Read(source);
        WavHeader after = WavReader.Read(sample);
        Assert.Equal(encoding, after.Encoding);
        Assert.Equal(channels, after.Channels);
        Assert.Equal(48000, after.SampleRate);
        Assert.Equal(Count, after.Frames);
        int start = (int)before.DataOffset + 1200 * before.BlockAlign;
        Assert.Equal(wav.AsSpan(start, Count * before.BlockAlign).ToArray(), bytes.AsSpan((int)after.DataOffset, (int)after.DataBytes).ToArray());
        Assert.Equal(0, bytes.Length % 2);
        Assert.Equal(wav, await server.Client.GetByteArrayAsync($"/api/media/{original.Id}/content"));
    }

    [Fact]
    public async Task AnAcceptedClipDurationCanExtendByOneSampleButTheFileCannot()
    {
        await using RunningServer server = await RunningServer.StartAsync();
        MediaSummary source = await UploadAsync(server, TestWav.Build(SampleEncoding.Pcm16, 1, 48000, 4800, (i, _) => 0.25));
        string url = $"/api/media/{source.Id}/excerpt?name=hit.wav&offset=0&length=";
        using HttpResponseMessage accepted = await server.Client.PostAsync(url + "0.10002", null);
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
        MediaSummary saved = (await accepted.Content.ReadFromJsonAsync(MediaJsonContext.Default.MediaSummary))!;
        Assert.Equal(source.Duration, saved.Duration);
        Assert.Equal(source.Bytes, saved.Bytes);
        using HttpResponseMessage refused = await server.Client.PostAsync(url + "0.10003", null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
    }

    [Fact]
    public async Task OutOfBoundsAndSubFrameSelectionsAreRefused()
    {
        await using RunningServer server = await RunningServer.StartAsync();
        MediaSummary file = await UploadAsync(server, TestWav.Build(SampleEncoding.Pcm16, 1, 48000, 4800, (_, _) => 0));
        string[] invalid = ["-1&length=1", "0&length=0", "0.05&length=0.06", "0&length=0.000001", "NaN&length=1"];
        foreach (string bounds in invalid)
        {
            using HttpResponseMessage response = await server.Client.PostAsync($"/api/media/{file.Id}/excerpt?name=hit.wav&offset={bounds}", null);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        }
        using HttpResponseMessage absent = await server.Client.PostAsync("/api/media/med_absent/excerpt?name=hit.wav&offset=0&length=1", null);
        Assert.Equal(HttpStatusCode.NotFound, absent.StatusCode);
    }

    [Fact]
    public async Task ConformCannotReadSomebodyElsesAudio()
    {
        await using RunningServer server = await RunningServer.StartAsync(ExportTestSupport.Hosted());
        byte[] wav = TestWav.Build(SampleEncoding.Pcm16, 1, 48000, 48000);
        MediaSummary source = await ExportTestSupport.UploadAsync(server, wav, "alice");
        string path = $"/api/media/{source.Id}/conform?offset=0&length=1&name=test.wav&rate=2";
        using HttpRequestMessage request = ExportTestSupport.Request(HttpMethod.Post, path, "bob");
        using HttpResponseMessage response = await server.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ConformSavesOnlyTheRequestedIntervalAndLeavesTheOriginalAlone()
    {
        await using RunningServer server = await RunningServer.StartAsync();
        byte[] wav = TestWav.Build(SampleEncoding.Pcm16, 1, 48000, 48000);
        MediaSummary source = await UploadAsync(server, wav);
        string path = $"/api/media/{source.Id}/conform?offset=0.25&length=0.5&name=Faster.wav&rate=";
        using HttpResponseMessage refused = await server.Client.PostAsync(path + "5", null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        using HttpResponseMessage response = await server.Client.PostAsync(path + "2", null);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        MediaSummary result = (await response.Content.ReadFromJsonAsync(MediaJsonContext.Default.MediaSummary))!;
        Assert.Equal(0.25, result.Duration);
        Assert.NotEqual(source.Id, result.Id);
        Assert.Equal("Faster.wav", result.Name);
        Assert.Equal(wav, await server.Client.GetByteArrayAsync($"/api/media/{source.Id}/content"));
    }

    private static async Task<MediaSummary> UploadAsync(RunningServer server, byte[] bytes)
    {
        using ByteArrayContent content = new(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        using HttpResponseMessage created = await server.Client.PostAsync("/api/media?name=source.wav", content);
        created.EnsureSuccessStatusCode();
        return (await created.Content.ReadFromJsonAsync(MediaJsonContext.Default.MediaSummary))!;
    }
}
