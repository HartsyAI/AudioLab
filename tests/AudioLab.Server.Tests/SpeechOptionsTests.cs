using System.Net;
using System.Net.Http.Json;
using AudioLab.Core.Model;
using AudioLab.Core.Transcription;
using AudioLab.Server.Transcription;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using static AudioLab.Server.Tests.TranscriptionTestSupport;

namespace AudioLab.Server.Tests;

public sealed class SpeechOptionsTests
{
    private const string Tiny = "whisper:tiny";

    [Theory]
    [InlineData("whisper:medium.en", "es", false)]
    [InlineData("whisper:turbo", "es", true)]
    [InlineData("whisper:base", "yue", false)]
    [InlineData(Tiny, "", false)]
    [InlineData(Tiny, "zz", false)]
    public void UnsupportedSettingsAreRejected(string model, string language, bool translate)
    {
        SpeechModelChoice choice = new(model, new SpeechOptions(language, translate));
        Assert.Throws<SpeechModelChoiceException>(() => SpeechChoices.Checked(choice));
    }

    [Theory]
    [InlineData("whisper:large-v3")]
    [InlineData("whisper:turbo")]
    public void V3VariantsAcceptCantonese(string model)
    {
        SpeechModelChoice choice = new(model, new SpeechOptions("yue", false));
        Assert.Equal(choice, SpeechChoices.Checked(choice));
    }

    [Fact]
    public async Task SettingsStayWithTheJobAcrossRestartAndChangeTheIdentityOfTheNextStart()
    {
        using TempFolder folder = new();
        await using TestStore store = TestStore.On(folder.Path);
        TranscriptionStore files = Files(store);
        List<SpeechOptions?> calls = [];
        FakeSpeechModel model = new()
        {
            ModelId = Tiny,
            Answer = (_, window) =>
            {
                calls.Add(window.Options);
                return [];
            },
        };
        ISpeechModels models = Registry(model);
        TranscriptionJobs jobs = Jobs(store, files, new FakeWindowSource(62), models);
        TranscriptionService service = Service(store, jobs, files, models);
        MediaRecord file = await store.UploadAsync(Users.Alice, Wav());
        SpeechOptions translate = new("fr", true);
        await service.ChooseAsync(Users.Alice, new SpeechModelChoice(Tiny, translate), None);
        await jobs.AddedAsync(file, None);
        Assert.True(await jobs.StepAsync(None));
        SpeechOptions transcribe = new("fr", false);
        await service.ChooseAsync(Users.Alice, new SpeechModelChoice(Tiny, transcribe), None);
        TranscriptionJobs recovered = Jobs(store, files, new FakeWindowSource(62), models);
        await RunToEndAsync(recovered);
        Assert.Equal(TranscriptionWindows.CountOf(62), calls.Count);
        Assert.All(calls, settings => Assert.Equal(translate, settings));
        Assert.Equal(translate, (await files.ReadTranscriptAsync(Users.Alice, file.Id, None))!.Options);
        calls.Clear();
        Assert.True((await recovered.StartAsync(Users.Alice, file, None)).Created);
        await RunToEndAsync(recovered);
        Assert.Equal(TranscriptionWindows.CountOf(62), calls.Count);
        Assert.All(calls, settings => Assert.Equal(transcribe, settings));
        Assert.False((await recovered.StartAsync(Users.Alice, file, None)).Created);
    }

    [Fact]
    public async Task TheRouteNormalizesLanguageAndRejectsAnUnknownCodeWithoutLosingTheChoice()
    {
        FakeSpeechModel model = new() { ModelId = Tiny };
        await using RunningServer server = await RunningServer.StartAsync(null, services => services.AddSingleton<ISpeechModel>(model));
        const string Path = "/api/transcription/speech-model";
        SpeechModelChoice choice = new(Tiny, new SpeechOptions(" FR ", true));
        using HttpResponseMessage ok = await server.Client.PutAsJsonAsync(Path, choice, TranscriptJsonContext.Default.SpeechModelChoice);
        ok.EnsureSuccessStatusCode();
        SpeechModelChoice invalid = new(Tiny, new SpeechOptions("zz", true));
        using HttpResponseMessage bad = await server.Client.PutAsJsonAsync(Path, invalid, TranscriptJsonContext.Default.SpeechModelChoice);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, bad.StatusCode);
        SpeechModelStatus? saved = await server.Client.GetFromJsonAsync(Path, TranscriptJsonContext.Default.SpeechModelStatus);
        Assert.Equal(new SpeechOptions("fr", true), saved?.Options);
    }

    [Fact]
    public async Task MultilingualOptionsReachTheNativeRequest()
    {
        using TempFolder folder = new();
        SpeechModelEntry entry = SpeechModelCatalog.Entries.Single(model => model.Id == Tiny);
        TranscriptionOptions options = new() { ModelsRoot = folder.Path };
        string dir = HartsyInferenceSpeechModel.ModelFolder(options, entry);
        Directory.CreateDirectory(dir);
        foreach (string name in HartsyInference.Audio.Pipelines.WhisperPipeline.ModelFiles.Select(file => file.Name))
        {
            File.WriteAllText(Path.Combine(dir, name), "fixture");
        }
        SpeechOptions? received = null;
        await using HartsyInferenceSpeechModel model = new(options, entry, NullLogger<HartsyInferenceSpeechModel>.Instance,
            native: (_, request) =>
            {
                received = new SpeechOptions(request.Language!, request.Translate);
                return "Hello";
            });
        SpeechOptions expected = new("de", true);
        await model.TranscribeAsync(new SpeechWindow(0, new float[16000], expected), None);
        Assert.Equal(expected, received);
    }
}
