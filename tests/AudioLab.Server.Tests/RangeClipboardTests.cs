using System.Text.Json;
using AudioLab.Core.Model;
using AudioLab.Core.Realtime;
using static AudioLab.Server.Tests.ExportTestSupport;

namespace AudioLab.Server.Tests;

public sealed class RangeClipboardTests
{
    [Fact]
    public async Task PasteKeepsMoreClipDataThanTheHubCanAcceptInOneRequest()
    {
        Dictionary<string, string?> limits = new() { ["AudioLab:HubMaxCommandChars"] = "256" };
        await using RunningServer server = await RunningServer.StartAsync(limits);
        ProjectId project = await CreateProjectAsync(server);
        string id = project.Value;
        string track = (await ApplyAsync(server, UserId.Local, project, "track_add", "\"kind\":\"instrument\",\"preset\":\"Organ\"")).Created.Single();
        for (int i = 0; i < 8; i++)
        {
            await ApplyAsync(server, UserId.Local, project, "midi_clip_add", $"\"track\":\"{track}\",\"start\":{i},\"length\":1");
        }
        await using HubClient writer = await HubClient.ConnectAsync(server);
        await writer.JoinAsync(id);
        string selection = $"\"project\":\"{id}\",\"tracks\":[\"{track}\"]";
        string copy = $"{{{selection},\"start\":0,\"end\":8,\"cut\":true}}";
        string paste = $"{{{selection},\"start\":12}}";
        Assert.True((await writer.ApplyAsync(id, "range_copy", copy)).Changed);
        Assert.True((await writer.ApplyAsync(id, "range_paste", paste)).Changed);
        using JsonDocument data = JsonDocument.Parse(await server.Client.GetStringAsync($"/api/projects/{id}"));
        JsonElement clips = data.RootElement.GetProperty("tracks")[0].GetProperty("midiClips");
        Assert.True(clips.GetRawText().Length > 256);
        Assert.Equal(8, clips.GetArrayLength());
        Assert.Equal(19, clips[7].GetProperty("start").GetDouble());
    }

    [Fact]
    public async Task OnlyTheCopyingConnectionCanPasteAndLeavingClearsItsSelection()
    {
        await using RunningServer server = await RunningServer.StartAsync();
        ProjectId project = await CreateProjectAsync(server);
        string id = project.Value;
        string track = (await ApplyAsync(server, UserId.Local, project, "track_add", "\"kind\":\"instrument\",\"preset\":\"Organ\"")).Created.Single();
        await ApplyAsync(server, UserId.Local, project, "midi_clip_add", $"\"track\":\"{track}\",\"start\":0,\"length\":2");
        await using HubClient writer = await HubClient.ConnectAsync(server);
        await using HubClient other = await HubClient.ConnectAsync(server);
        await writer.JoinAsync(id);
        await other.JoinAsync(id);
        string selection = $"\"project\":\"{id}\",\"tracks\":[\"{track}\"]";
        string copy = $"{{{selection},\"start\":0,\"end\":2}}";
        string paste = $"{{{selection},\"start\":3}}";
        CommandReply reply = await writer.ApplyAsync(id, "range_copy", copy);
        Assert.True(reply.Succeeded);
        Assert.False(reply.Changed);
        Assert.False((await other.ApplyAsync(id, "range_paste", paste)).Succeeded);
        string empty = $"{{{selection},\"start\":8,\"end\":9,\"cut\":true}}";
        Assert.False((await writer.ApplyAsync(id, "range_copy", empty)).Succeeded);
        Assert.True((await writer.ApplyAsync(id, "range_paste", paste)).Changed);
        Assert.True((await writer.UndoAsync(id)).Changed);
        await writer.LeaveAsync(id);
        await writer.JoinAsync(id);
        Assert.False((await writer.ApplyAsync(id, "range_paste", paste)).Succeeded);
    }
}
