using System.Net;
using System.Text;
using AudioLab.Audio.Tests.Support;
using AudioLab.Core.Model;
using AudioLab.Server.Doors;
using static AudioLab.Server.Tests.ExportTestSupport;

namespace AudioLab.Server.Tests;

public sealed class ScoreExportTests
{
    [Fact]
    public async Task TheOwnerDownloadsTheOpenScoreVerbatimUntilItIsRemoved()
    {
        await using RunningServer server = await RunningServer.StartAsync(Hosted());
        UserId owner = ProxyDoor.UserFor("hosted", "alice");
        ProjectId project = await CreateProjectAsync(server, user: "alice");
        MediaSummary media = await UploadAsync(server, TestWav.Build(SampleEncoding.Pcm16, 1, 48000, 48000, (_, _) => 0), "alice");
        string track = (await ApplyAsync(server, owner, project, "track_add", "\"kind\":\"audio\"")).Created.Single();
        string clip = (await ApplyAsync(server, owner, project, "clip_add",
            $"\"track\":\"{track}\",\"media\":\"{media.Id}\",\"duration\":1,\"start\":10")).Created.Single();
        string route = $"/api/projects/{project.Value}/clips/{clip}/score.abc";
        const string Abc = "X:1\nT:Étude\nK:C\nCDEF|\n";
        await ApplyAsync(server, owner, project, "score_set", $"\"clip\":\"{clip}\",\"abc\":\"X:1\\nT:Étude\\nK:C\\nCDEF|\\n\"");
        using HttpRequestMessage request = Request(HttpMethod.Get, route, "alice");
        using HttpResponseMessage response = await server.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.EndsWith(".abc", response.Content.Headers.ContentDisposition?.FileNameStar, StringComparison.Ordinal);
        Assert.Equal(Encoding.UTF8.GetBytes(Abc), await response.Content.ReadAsByteArrayAsync());

        using HttpRequestMessage other = Request(HttpMethod.Get, route, "bob");
        using HttpResponseMessage hidden = await server.Client.SendAsync(other);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        await ApplyAsync(server, owner, project, "score_clear", $"\"clip\":\"{clip}\"");
        using HttpRequestMessage empty = Request(HttpMethod.Get, route, "alice");
        using HttpResponseMessage refused = await server.Client.SendAsync(empty);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
    }
}
