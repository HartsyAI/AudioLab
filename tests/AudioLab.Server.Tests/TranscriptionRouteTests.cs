using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AudioLab.Core.Model;
using AudioLab.Core.Transcription;
using AudioLab.Server.Transcription;
using Microsoft.Extensions.DependencyInjection;

namespace AudioLab.Server.Tests;

/// <summary>The transcription routes over HTTP: each status code the design names (D97), through the real server.</summary>
public sealed class TranscriptionRouteTests
{
    private const string UnknownId = "med_00000000000000000000000000000000";

    // Windows reports a full disk as 0x80070070; Unix reports ENOSPC, 28 (see StoreIoErrors).
    private static int DiskFullCode => OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28;

    [Fact]
    public async Task AnUnknownMediaIsNotFound()
    {
        await using RunningServer server = await RunningServer.StartAsync();

        HttpResponseMessage missing = await server.Client.GetAsync($"/api/media/{UnknownId}/transcription");
        HttpResponseMessage plausibleId = await server.Client.GetAsync("/api/media/not-an-id/transcription");
        HttpResponseMessage malformed = await server.Client.GetAsync("/api/media/a%20b/transcription");

        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, plausibleId.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
    }

    [Fact]
    public async Task AStartIsCreatedOnceAndThenAnsweredWithTheJobThatIsThere()
    {
        await using RunningServer server = await RunningServer.StartAsync(
            new Dictionary<string, string?> { ["AudioLab:Transcription:ModelTimeout"] = "00:00:05", ["AudioLab:Transcription:Retries"] = "0" },
            services => services.AddSingleton<ISpeechModel>(new HangingSpeechModel()));
        await SetAutomaticAsync(server.Client, false);
        string id = await UploadAsync(server.Client, "clip.wav");

        HttpResponseMessage first = await server.Client.PostAsync($"/api/media/{id}/transcription", null);
        HttpResponseMessage second = await server.Client.PostAsync($"/api/media/{id}/transcription", null);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
    }

    [Fact]
    public async Task ATranscriptThatIsNotDoneIsAConflictAndANotReadableOneIsRefused()
    {
        FakeSpeechModel model = new() { ModelId = SpeechModelCatalog.DefaultSpeechModel };
        model.BlockAt(0);
        await using RunningServer server = await RunningServer.StartAsync(
            null,
            services => services.AddSingleton<ISpeechModel>(model));
        string id = await UploadAsync(server.Client, "clip.wav");
        await server.Client.PostAsync($"/api/media/{id}/transcription", null);
        await model.Entered.WaitAsync(TimeSpan.FromSeconds(30));

        HttpResponseMessage early = await server.Client.GetAsync($"/api/media/{id}/transcript");
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);

        model.Release();
        await WaitForStateAsync(server.Client, id, "done");
        string stored = Directory.EnumerateFiles(server.StoreFolder, "t*.transcript.json", SearchOption.AllDirectories).Single();
        File.WriteAllText(stored, "not json at all");
        HttpResponseMessage refused = await server.Client.GetAsync($"/api/media/{id}/transcript");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
    }

    [Fact]
    public async Task ATranscriptOfAJobThatHasNoTranscriptYetIsAConflict()
    {
        await using RunningServer server = await RunningServer.StartAsync(
            new Dictionary<string, string?> { ["AudioLab:Transcription:ModelTimeout"] = "00:00:05", ["AudioLab:Transcription:Retries"] = "0" },
            services => services.AddSingleton<ISpeechModel>(new HangingSpeechModel()));
        string id = await UploadAsync(server.Client, "clip.wav");
        await server.Client.PostAsync($"/api/media/{id}/transcription", null);

        HttpResponseMessage transcript = await server.Client.GetAsync($"/api/media/{id}/transcript");

        Assert.Equal(HttpStatusCode.Conflict, transcript.StatusCode);
    }

    [Fact]
    public async Task TheLimitOfQueuedJobsIsTooManyRequests()
    {
        await using RunningServer server = await RunningServer.StartAsync(
            new Dictionary<string, string?>
            {
                ["AudioLab:Transcription:MaxQueuedPerUser"] = "1",
                ["AudioLab:Transcription:ModelTimeout"] = "00:00:05",
                ["AudioLab:Transcription:Retries"] = "0",
            },
            services => services.AddSingleton<ISpeechModel>(new HangingSpeechModel()));
        string first = await UploadAsync(server.Client, "one.wav");
        string second = await UploadAsync(server.Client, "two.wav");
        await server.Client.PostAsync($"/api/media/{first}/transcription", null);

        HttpResponseMessage refused = await server.Client.PostAsync($"/api/media/{second}/transcription", null);

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
    }

    [Fact]
    public async Task AStoreThatCannotBeWrittenIsServiceUnavailableAndAFullDiskIsInsufficientStorage()
    {
        await using RunningServer unavailable = await RunningServer.StartAsync(
            null,
            services => services.AddSingleton<IAudioWindowSource>(
                new BrokenWindowSource(10, new IOException("The store is locked."), onDuration: true)));
        string id = await UploadAsync(unavailable.Client, "clip.wav");
        HttpResponseMessage answer = await unavailable.Client.PostAsync($"/api/media/{id}/transcription", null);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, answer.StatusCode);

        await using RunningServer full = await RunningServer.StartAsync(
            null,
            services => services.AddSingleton<IAudioWindowSource>(
                new BrokenWindowSource(10, new IOException("No space.", DiskFullCode), onDuration: true)));
        string fullId = await UploadAsync(full.Client, "clip.wav");
        HttpResponseMessage outOfRoom = await full.Client.PostAsync($"/api/media/{fullId}/transcription", null);
        Assert.Equal(HttpStatusCode.InsufficientStorage, outOfRoom.StatusCode);
    }

    [Fact]
    public async Task TheSpeechModelIsReadAndChosenOverHttpAndABadBodyIsAClientError()
    {
        FakeSpeechModel model = new() { ModelId = SpeechModelCatalog.DefaultSpeechModel };
        await using RunningServer server = await RunningServer.StartAsync(null, services => services.AddSingleton<ISpeechModel>(model));

        HttpResponseMessage read = await server.Client.GetAsync("/api/transcription/speech-model");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Contains(SpeechModelCatalog.DefaultSpeechModel, await read.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        using StringContent asText = new(SpeechModelCatalog.DefaultSpeechModel, System.Text.Encoding.UTF8, "text/plain");
        HttpResponseMessage plain = await server.Client.PutAsync("/api/transcription/speech-model", asText);
        Assert.Equal(HttpStatusCode.BadRequest, plain.StatusCode);

        using StringContent malformed = new("{not json", System.Text.Encoding.UTF8, "application/json");
        HttpResponseMessage broken = await server.Client.PutAsync("/api/transcription/speech-model", malformed);
        Assert.Equal(HttpStatusCode.BadRequest, broken.StatusCode);

        using StringContent unknown = new("{\"model\":\"not-installed\"}", System.Text.Encoding.UTF8, "application/json");
        HttpResponseMessage refused = await server.Client.PutAsync("/api/transcription/speech-model", unknown);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);

        using StringContent chosen = new(
            "{\"model\":\"" + SpeechModelCatalog.DefaultSpeechModel + "\"}",
            System.Text.Encoding.UTF8,
            "application/json");
        HttpResponseMessage accepted = await server.Client.PutAsync("/api/transcription/speech-model", chosen);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    [Fact]
    public async Task AModelWithMissingFilesIsNotInstalledAndItsChoiceIsRefusedOverHttp()
    {
        using TempFolder models = new();
        await using RunningServer server = await RunningServer.StartAsync(
            new Dictionary<string, string?> { ["AudioLab:Transcription:ModelsRoot"] = models.Path },
            null);

        HttpResponseMessage read = await server.Client.GetAsync("/api/transcription/speech-model");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Contains("\"installed\":[]", await read.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        using StringContent chosen = new(
            "{\"model\":\"" + SpeechModelCatalog.DefaultSpeechModel + "\"}",
            System.Text.Encoding.UTF8,
            "application/json");
        HttpResponseMessage refused = await server.Client.PutAsync("/api/transcription/speech-model", chosen);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
    }

    [Fact]
    public async Task AProxyUploadCannotStartWorkWithoutProcessingPermission()
    {
        FakeSpeechModel model = new();
        await using RunningServer server = await RunningServer.StartAsync(
            ExportTestSupport.Swarm(), services => services.AddSingleton<ISpeechModel>(model));
        MediaSummary file = await ExportTestSupport.UploadAsync(server, TranscriptionTestSupport.Wav(), "alice");
        using HttpRequestMessage request = ExportTestSupport.Request(HttpMethod.Get, $"/api/media/{file.Id}/transcription", "alice");
        using HttpResponseMessage response = await server.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, model.Calls);
    }

    [Fact]
    public async Task AddingAnExistingUploadStartsOneJobAndReferencingItAgainNeverReplacesIt()
    {
        FakeSpeechModel model = new();
        await using RunningServer server = await RunningServer.StartAsync(null, services => services.AddSingleton<ISpeechModel>(model));
        await SetAutomaticAsync(server.Client, false);
        MediaSummary media = await ExportTestSupport.UploadAsync(server, TranscriptionTestSupport.Wav());
        ProjectId project = await ExportTestSupport.CreateProjectAsync(server);
        await SetAutomaticAsync(server.Client, true);
        await ExportTestSupport.AddClipAsync(server, UserId.Local, project, media);
        await WaitForStateAsync(server.Client, media.Id, "done");
        ProjectId other = await ExportTestSupport.CreateProjectAsync(server, "Other song");
        await ExportTestSupport.AddClipAsync(server, UserId.Local, other, media);
        await WaitForStateAsync(server.Client, media.Id, "done");
        Assert.Equal(1, model.Calls);
    }

    [Fact]
    public async Task UploadStartsOnlyWhenEnabledAndTheChosenModelIsInstalled()
    {
        FakeSpeechModel model = new() { ModelId = SpeechModelCatalog.DefaultSpeechModel };
        await using RunningServer server = await RunningServer.StartAsync(null, services => services.AddSingleton<ISpeechModel>(model));
        string first = await UploadAsync(server.Client, "automatic.wav");
        await WaitForStateAsync(server.Client, first, "done");
        await SetAutomaticAsync(server.Client, false);
        string skipped = await UploadAsync(server.Client, "manual.wav");
        using HttpResponseMessage missing = await server.Client.GetAsync($"/api/media/{skipped}/transcription");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        await SetAutomaticAsync(server.Client, true);
        string last = await UploadAsync(server.Client, "next.wav");
        await WaitForStateAsync(server.Client, last, "done");
        Assert.Equal(2, model.Calls);

        await using RunningServer empty = await RunningServer.StartAsync();
        string id = await UploadAsync(empty.Client, "no-model.wav");
        using HttpResponseMessage noModel = await empty.Client.GetAsync($"/api/media/{id}/transcription");
        Assert.Equal(HttpStatusCode.NotFound, noModel.StatusCode);
    }

    private static async Task SetAutomaticAsync(HttpClient client, bool enabled)
    {
        using HttpResponseMessage response = await client.PutAsJsonAsync("/api/transcription/speech-model/automatic",
            new AutomaticTranscription(enabled), TranscriptJsonContext.Default.AutomaticTranscription);
        response.EnsureSuccessStatusCode();
        SpeechModelStatus? status = await response.Content.ReadFromJsonAsync(TranscriptJsonContext.Default.SpeechModelStatus);
        Assert.Equal(enabled, status?.Automatic);
    }

    private static async Task<string> UploadAsync(HttpClient client, string name)
    {
        using ByteArrayContent content = new(TranscriptionTestSupport.Wav());
        content.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        HttpResponseMessage response = await client.PostAsync($"/api/media?name={name}", content);
        response.EnsureSuccessStatusCode();
        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetString()!;
    }

    private static async Task WaitForStateAsync(HttpClient client, string id, string state)
    {
        for (int attempt = 0; attempt < 500; attempt++)
        {
            HttpResponseMessage response = await client.GetAsync($"/api/media/{id}/transcription");
            using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (json.RootElement.GetProperty("state").GetString() == state)
            {
                return;
            }
            await Task.Delay(20);
        }
        Assert.Fail($"The job never reached {state}.");
    }
}
