using AudioLab.Core.Transcription;
using AudioLab.Engine;
using AudioLab.Server.Transcription;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace AudioLab.Server.Tests;

public sealed class SpeechGpuAdmissionTests
{
    private static readonly SpeechModelEntry _model = SpeechModelCatalog.Entries[0];

    [Theory]
    [InlineData("Desktop", "auto", true, true)]
    [InlineData("Hosted", "cuda", true, true)]
    [InlineData("Desktop", "other", true, true)]
    [InlineData("Desktop", "cpu", true, false)]
    [InlineData("Desktop", "auto", false, false)]
    [InlineData("Hosted", "auto", false, false)]
    public async Task OnlySharedGpuLoadsRequireAdmission(string door, string device, bool shared, bool expected)
    {
        using TempFolder folder = new();
        Dictionary<string, string?> settings = new()
        {
            ["urls"] = "http://127.0.0.1:0",
            ["AudioLab:Storage:Root"] = folder.Path,
            ["AudioLab:Door:Kind"] = door,
            ["AudioLab:Door:ProxySecret"] = new string('a', 32),
            ["AudioLab:ModelsRoot"] = folder.Path,
            ["AudioLab:Transcription:Device"] = device,
            ["AudioLab:Transcription:SharedDevice"] = shared.ToString(),
        };
        string path = Path.Combine(folder.Path, "Audio", "stt", _model.Folder);
        Directory.CreateDirectory(path);
        string[] files =
            ["model.safetensors", "vocab.json", "merges.txt", "config.json", "added_tokens.json", "tokenizer_config.json", "generation_config.json"];
        foreach (string name in files)
        {
            File.WriteAllText(Path.Combine(path, name), "fixture");
        }
        await using WebApplication app = ServerHost.Build([], settings);
        Assert.Equal(expected, app.Services.GetService<SpeechGpuAdmission>() is not null);
        if (expected)
        {
            ISpeechModel model = app.Services.GetRequiredService<ISpeechModel>();
            SpeechWindow window = new(0, new float[16000]);
            SpeechModelException error = await Assert.ThrowsAsync<SpeechModelException>(() => model.TranscribeAsync(window, CancellationToken.None));
            Assert.False(error.Retryable);
            Assert.IsType<VramRefusal>(error.InnerException);
            Assert.Contains("CPU transcription", error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task TheResolvedModelAndDeviceAreVerifiedBeforeAReservationIsGranted()
    {
        TimeProvider clock = TimeProvider.System;
        SharedDeviceVramCoordinator coordinator = new(
            (device, _) => Task.FromResult<VramReading?>(new VramReading(device, 500, true, clock.GetTimestamp())),
            clock,
            TimeSpan.FromSeconds(5));
        SpeechGpuAdmission wrong = new(coordinator, (_, _) => new VramRequest("other", "gpu0", 500));
        await Assert.ThrowsAsync<VramRefusal>(() => wrong.AcquireAsync(_model, "auto", CancellationToken.None));
        SpeechGpuAdmission admission = new(coordinator, (entry, selector) =>
            selector == "cuda" ? new VramRequest(entry.Id, "gpu0", 500) : null);
        await Assert.ThrowsAsync<VramRefusal>(() => admission.AcquireAsync(_model, "auto", CancellationToken.None));
        using VramLease lease = await admission.AcquireAsync(_model, "cuda", CancellationToken.None);
        Assert.Equal("gpu0", lease.Request.Device);
        Assert.Equal(_model.Id, lease.Request.Model);
    }
}
