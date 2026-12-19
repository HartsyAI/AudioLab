using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using AudioLab.Audio.Tests.Support;
using AudioLab.Core.Model;
using AudioLab.Server.Render;
using static AudioLab.Server.Tests.ExportTestSupport;

namespace AudioLab.Server.Tests;

public sealed class InstrumentBounceTests
{
    private static readonly UserId _owner = UserId.Local;

    private static async Task<string> InstrumentAsync(RunningServer server, ProjectId project, string preset)
    {
        string add = $"\"kind\":\"instrument\",\"preset\":\"{preset}\",\"name\":\"Keys\"";
        return (await ApplyAsync(server, _owner, project, "track_add", add)).Created.Single();
    }

    private static async Task NotesAsync(RunningServer server, ProjectId project, string track, int length)
    {
        string add = FormattableString.Invariant($"\"track\":\"{track}\",\"start\":0,\"length\":{length}");
        string clip = (await ApplyAsync(server, _owner, project, "midi_clip_add", add)).Created.Single();
        await ApplyAsync(server, _owner, project, "midi_note_add", $"\"clip\":\"{clip}\",\"pitch\":60,\"start\":0.5,\"duration\":0.5");
    }

    [Fact]
    public async Task BounceMatchesTheSingleStemWithItsTailDespiteAnotherLongerSoloedInstrument()
    {
        await using RunningServer server = await RunningServer.StartAsync();
        ProjectId project = await CreateProjectAsync(server);
        string track = await InstrumentAsync(server, project, "Organ");
        await NotesAsync(server, project, track, 1);
        await ApplyAsync(server, _owner, project, "effect_add", $"\"track\":\"{track}\",\"kind\":\"reverb\"");
        string other = await InstrumentAsync(server, project, "Soft Keys");
        await NotesAsync(server, project, other, 20);
        await ApplyAsync(server, _owner, project, "mixer_set_track_soloed", $"\"track\":\"{other}\",\"soloed\":true");

        string url = $"/api/projects/{project.Value}/export/instrument/{track}";
        using HttpResponseMessage response = await server.Client.PostAsync(url, null);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        MediaSummary file = (await response.Content.ReadFromJsonAsync(MediaJsonContext.Default.MediaSummary))!;
        Assert.Equal(SampleEncoding.Float32, file.Encoding);
        Assert.InRange(file.Duration, 1.1, 19.9);
        byte[] actual = await server.Client.GetByteArrayAsync($"/api/media/{file.Id}/content");
        WavInfo wave = WavInfo.Parse(actual);
        Assert.Equal(0, wave.Sample(23999, 0));
        Assert.Contains(Enumerable.Range(48000, 4800), i => Math.Abs(wave.Sample(i, 0)) > 0.0001);

        string json = $"{{\"format\":\"float32\",\"end\":1,\"tracks\":[\"{track}\"]}}";
        using HttpResponseMessage stems = await ExportAsync(server, project, "stems", json);
        Assert.Equal(HttpStatusCode.OK, stems.StatusCode);
        using ZipArchive zip = new(new MemoryStream(await stems.Content.ReadAsByteArrayAsync()));
        await using Stream stem = await Assert.Single(zip.Entries).OpenAsync();
        using MemoryStream expected = new();
        await stem.CopyToAsync(expected);
        Assert.Equal(expected.ToArray(), actual);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALongerTrackCannotCutOffASamplersOneShotOrRelease(bool oneShot)
    {
        await using RunningServer server = await RunningServer.StartAsync();
        ProjectId project = await CreateProjectAsync(server);
        MediaSummary sample = await UploadAsync(server, TestWav.Build(SampleEncoding.Pcm16, 1, 48000, 240000, (_, _) => 0.25));
        string track = await InstrumentAsync(server, project, "Sampler");
        await ApplyAsync(server, _owner, project, "instrument_set_sample", $"\"track\":\"{track}\",\"sample\":\"{sample.Id}\"");
        if (oneShot)
        {
            await ApplyAsync(server, _owner, project, "instrument_set_one_shot", $"\"track\":\"{track}\",\"oneShot\":true");
        }
        await NotesAsync(server, project, track, 1);
        string other = await InstrumentAsync(server, project, "Soft Keys");
        await NotesAsync(server, project, other, 20);
        using HttpResponseMessage response = await server.Client.PostAsync($"/api/projects/{project.Value}/export/instrument/{track}", null);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        MediaSummary file = (await response.Content.ReadFromJsonAsync(MediaJsonContext.Default.MediaSummary))!;
        Assert.True(file.Duration > 1, $"The sampler was cut off at {file.Duration} seconds.");
        WavInfo wave = WavInfo.Parse(await server.Client.GetByteArrayAsync($"/api/media/{file.Id}/content"));
        Assert.True(wave.Sample(48001, 0) > 0);
        if (oneShot)
        {
            Assert.Equal(5.5, file.Duration, 4);
            Assert.True(wave.Sample(263000, 0) > 0);
        }
    }

    [Fact]
    public async Task MissingNotesMissingSampleAndMuteAreExplainedBeforeWritingMedia()
    {
        await using RunningServer server = await RunningServer.StartAsync();
        ProjectId project = await CreateProjectAsync(server);
        async Task RefusedAsync(string track, string reason)
        {
            using HttpResponseMessage response = await server.Client.PostAsync($"/api/projects/{project.Value}/export/instrument/{track}", null);
            Assert.Equal(ExportRefusals.Status(ExportRefusal.Empty), (int)response.StatusCode);
            Assert.Contains(reason, await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        }
        string synth = await InstrumentAsync(server, project, "Organ");
        await RefusedAsync(synth, "notes");
        await NotesAsync(server, project, synth, 1);
        await ApplyAsync(server, _owner, project, "mixer_set_track_muted", $"\"track\":\"{synth}\",\"muted\":true");
        await RefusedAsync(synth, "unmute");
        string sampler = await InstrumentAsync(server, project, "Sampler");
        await NotesAsync(server, project, sampler, 1);
        await RefusedAsync(sampler, "sample");
    }
}
