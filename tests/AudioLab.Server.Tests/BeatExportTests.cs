using System.Net;
using System.Net.Http.Json;
using AudioLab.Audio.Tests.Support;
using AudioLab.Core.Model;
using AudioLab.Server.Render;
using static AudioLab.Server.Tests.ExportTestSupport;

namespace AudioLab.Server.Tests;

public sealed class BeatExportTests
{
    private static async Task<ProjectId> MakeBeatAsync(RunningServer server)
    {
        ProjectId project = await CreateProjectAsync(server);
        MediaSummary hit = await UploadAsync(server, TestWav.Build(SampleEncoding.Pcm16, 1, 48000, 480, (_, _) => 0.25));
        string lane = (await ApplyAsync(server, UserId.Local, project, "beat_lane_add", $"\"media\":\"{hit.Id}\"")).Created.Single();
        await ApplyAsync(server, UserId.Local, project, "beat_lane_set_steps", $"\"lane\":\"{lane}\",\"steps\":[1],\"on\":true");
        return project;
    }

    [Fact]
    public async Task AStoredBeatContainsJustTheTimedHitsAndTail()
    {
        await using RunningServer server = await RunningServer.StartAsync();
        ProjectId project = await MakeBeatAsync(server);
        string route = $"/api/projects/{project.Value}/export/beat?start=3&repeats=2";
        using HttpResponseMessage response = await server.Client.PostAsync(route, null);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        MediaSummary saved = (await response.Content.ReadFromJsonAsync(MediaJsonContext.Default.MediaSummary))!;
        Assert.Equal(5, saved.Duration);
        Assert.Equal(SampleEncoding.Float32, saved.Encoding);
        WavInfo file = WavInfo.Parse(await server.Client.GetByteArrayAsync($"/api/media/{saved.Id}/content"));
        Assert.Equal(240000, file.Frames);
        Assert.Equal(0, file.Sample(5999, 0));
        Assert.Equal(0.25, file.Sample(6000, 0), 4);
        Assert.Equal(0.25, file.Sample(102000, 1), 4);
        Assert.Equal(0, file.Sample(102480, 1));
        Assert.Equal(0, file.Sample(239999, 0));
    }

    [Fact]
    public async Task InvalidRequestsAndEmptyPatternsAreRefused()
    {
        await using RunningServer server = await RunningServer.StartAsync();
        ProjectId project = await CreateProjectAsync(server);
        string path = $"/api/projects/{project.Value}/export/beat";
        using HttpResponseMessage bad = await server.Client.PostAsync(path + "?start=0&repeats=3", null);
        Assert.Equal(ExportRefusals.Status(ExportRefusal.BadOptions), (int)bad.StatusCode);
        using HttpResponseMessage empty = await server.Client.PostAsync(path + "?start=0&repeats=1", null);
        Assert.Equal(ExportRefusals.Status(ExportRefusal.Empty), (int)empty.StatusCode);
    }

    [Fact]
    public async Task ARejectedUploadDoesNotBlockTheNextRender()
    {
        Dictionary<string, string?> settings = new() { ["AudioLab:Media:MaxUploadBytes"] = "2048" };
        await using RunningServer server = await RunningServer.StartAsync(settings);
        ProjectId project = await MakeBeatAsync(server);
        string route = $"/api/projects/{project.Value}/export/beat?start=0&repeats=8";
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using HttpResponseMessage response = await server.Client.PostAsync(route, null).WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        }
    }
}
