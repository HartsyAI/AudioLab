using System.Net.Http.Json;
using AudioLab.Core.Model;
using AudioLab.Server.Configuration;
using AudioLab.Server.Stems;
using HartsyInference.Engine.Registry;

namespace AudioLab.Server.Tests;

public sealed class StemCatalogTests
{
    [Fact]
    public async Task ListsEngineOutputsWithoutAConfiguredRoot()
    {
        await using RunningServer server = await RunningServer.StartAsync();
        StemModels reply = await ReadAsync(server);
        Assert.True(reply.Desktop);
        Assert.False(reply.RootConfigured);
        Assert.Contains(reply.Models, item => item.Id == "htdemucs");
        Assert.Contains(reply.Models, item => item.Id == "htdemucs_6s");
        foreach (StemModel item in reply.Models)
        {
            StemSeparatorInfo info = Assert.Single(ModelCatalog.StemSeparators, entry => entry.Id == item.Id);
            Assert.Equal(info.Sources, item.Sources);
        }
        Assert.All(reply.Models, model => Assert.False(model.CheckpointPresent));
    }

    [Theory]
    [InlineData("Audio", "htdemucs", ".th")]
    [InlineData("audio", "htdemucs_6s", ".safetensors")]
    public async Task RefreshSeesOnlySupportedLocalCheckpoints(string audio, string id, string extension)
    {
        using TempFolder root = new();
        Dictionary<string, string?> config = new() { ["AudioLab:ModelsRoot"] = root.Path };
        await using RunningServer server = await RunningServer.StartAsync(config);
        string folder = Path.Combine(root.Path, audio, "fx", "demucs");
        Assert.True((await ReadAsync(server)).RootConfigured);
        Assert.False(Directory.Exists(folder));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "htdemucs_ft.th"), "ensemble");
        File.WriteAllText(Path.Combine(folder, "htdemucs.th.partial"), "incomplete");
        string local = Path.Combine(folder, id + extension);
        File.WriteAllText(local, "fixture");
        StemModels result = await ReadAsync(server);
        Assert.DoesNotContain(result.Models, model => model.Id == "htdemucs_ft");
        Assert.Equal(id, Assert.Single(result.Models, model => model.CheckpointPresent).Id);
        StemCatalog catalog = new(new AudioLabOptions { ModelsRoot = root.Path });
        Assert.Equal(Path.GetFullPath(local), Path.GetFullPath(catalog.Checkpoint(id)!),
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        Assert.Null(catalog.Checkpoint("htdemucs_ft"));
        Assert.Null(catalog.Checkpoint("../demucs/" + id));
        File.Delete(local);
        Assert.All((await ReadAsync(server)).Models, model => Assert.False(model.CheckpointPresent));
    }

    [Fact]
    public void HostedServersDoNotAdvertiseDesktopCheckpoints()
    {
        using TempFolder root = new();
        StemCatalog catalog = new(new AudioLabOptions { Door = new DoorOptions { Kind = DoorKind.Hosted }, ModelsRoot = root.Path });
        StemModels result = catalog.List();
        Assert.False(result.Desktop);
        Assert.False(result.RootConfigured);
        Assert.Empty(result.Models);
    }

    private static async Task<StemModels> ReadAsync(RunningServer server)
    {
        return Assert.IsType<StemModels>(await server.Client.GetFromJsonAsync("/api/stems/models", MediaJsonContext.Default.StemModels));
    }
}
