using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using AudioLab.Audio.Tests.Support;
using AudioLab.Core.Model;

namespace AudioLab.Server.Tests;

public sealed class MediaTempoTests
{
    [Fact]
    public async Task EstimateUsesOnlyTheRequestedExcerptAndRejectsInvalidBounds()
    {
        await using RunningServer server = await RunningServer.StartAsync();
        byte[] wav = TestWav.Build(SampleEncoding.Pcm16, 1, 48000, 48000 * 8,
            (i, _) => i >= 48000 * 4 && i % 24000 < 240 ? 0.5 : 0);
        using ByteArrayContent content = new(wav);
        content.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        using HttpResponseMessage created = await server.Client.PostAsync("/api/media?name=beat.wav", content);
        MediaSummary summary = (await created.Content.ReadFromJsonAsync(MediaJsonContext.Default.MediaSummary))!;
        string route = $"/api/media/{summary.Id}/tempo";
        TempoEstimate? intro = await server.Client.GetFromJsonAsync($"{route}?offset=0&length=4", MediaJsonContext.Default.TempoEstimate);
        TempoEstimate? beat = await server.Client.GetFromJsonAsync($"{route}?offset=4&length=4", MediaJsonContext.Default.TempoEstimate);
        Assert.NotNull(intro);
        Assert.Null(intro.Bpm);
        Assert.Equal(120, beat!.Bpm);
        using HttpResponseMessage invalid = await server.Client.GetAsync($"{route}?offset=-1&length=0");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using HttpResponseMessage missing = await server.Client.GetAsync("/api/media/med_nothing/tempo?offset=0&length=4");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }
}
