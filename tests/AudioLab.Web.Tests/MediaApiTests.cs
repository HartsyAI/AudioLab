using System.Net;
using System.Text;
using System.Text.Json;
using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Core.Transcription;
using AudioLab.Web.Screens;
using AudioLab.Web.Services;

namespace AudioLab.Web.Tests;

/// <summary>Holds the media api tests.</summary>
public sealed class MediaApiTests
{
    /// <summary>Only the lyric model receives vocal text and explicit timing metadata.</summary>
    [Fact]
    public void TurboSendsOnlySupportedMeterNumeratorsAndKeepsLyricsSeparate()
    {
        SoundSettings settings = new(Tempo: true);
        GenerateSound song = settings.Request("acestep", "Piano", 94.5, 6, "Line one\nLine two");
        Assert.Equal(new GenerateSound("acestep", "Piano", 5, Lyrics: "Line one\nLine two", Bpm: 95, BeatsPerBar: 6), song);
        Assert.Null(settings.Request("acestep", "Piano", 95, 7).BeatsPerBar);
        Assert.Equal(new GenerateSound("acestep", "Piano", 5), new SoundSettings().Request("acestep", "Piano", 95, 4));
        Assert.Equal(new GenerateSound("musicgen", "Piano, 95 BPM", 5), settings.Request("musicgen", "Piano", 95, 4, "Private verse"));
        Assert.NotNull((settings with { Steps = "21" }).Error(30, GenerateSound.StepLimit("acestep")));
    }

    /// <summary>Tempo is a description hint for instrumentals. Sound effects and existing tempo tags keep their own prompts.</summary>
    [Fact]
    public void SoundPromptsRespectEngineCapabilities()
    {
        SoundSettings settings = new("4.5", "6", "0", true);
        Assert.Null(settings.Error(11.88));
        Assert.Equal(new GenerateSound("stableaudio", "Slow strings, 121 BPM", 4.5, 6, 0),
            settings.Request("stableaudio", "Slow strings", 120.5));
        Assert.Equal("Slow strings 90 bpm", settings.Request("stableaudio", "Slow strings 90 bpm", 120).Prompt);
        Assert.Equal("Rain", settings.Request("stableaudio", "Rain", null).Prompt);
        Assert.NotNull((settings with { Seconds = "NaN" }).Error(11.88));
        Assert.NotNull((settings with { Seconds = "11.89" }).Error(11.88));
        Assert.NotNull((settings with { Seed = "-1" }).Error(11.88));
        Assert.NotNull((settings with { Steps = "0" }).Error(11.88));
        Assert.Equal(new GenerateSound("audiogen", "Rain", 4.5, Seed: 0), settings.Request("audiogen", "Rain", null));
        Assert.Equal(new GenerateSound("musicgen", "Piano, 95 BPM", 4.5, Seed: 0), settings.Request("musicgen", "Piano", 95));
    }

    /// <summary>Music and sound have separate choices, even when a previously selected model is missing.</summary>
    [Fact]
    public void ModelChoicesStayWithTheirGenerationMode()
    {
        SoundInventory music = new("musicgen", "MusicGen Small", 32000, 30, null);
        SoundInventory audio = new("audiogen", "AudioGen Medium", 16000, 30, null);
        SoundInventory stable = new("stableaudio", "Stable Audio Open Small", 44100, 11.88, "Missing files");
        SoundChoices choices = new() { Models = [stable, music, audio] };
        Assert.Equal(music, choices.Selected(true));
        Assert.Equal(audio, choices.Selected(false));
        Assert.Equal(["stableaudio", "musicgen"], choices.Items(true, null).Select(item => item.Id));
        Assert.Equal(["stableaudio", "audiogen"], choices.Items(false, null).Select(item => item.Id));
        choices.Choose(true, "stableaudio");
        Assert.Equal(stable, choices.Selected(true));
        Assert.Equal(audio, choices.Selected(false));
        choices.Models = [];
        Assert.Null(choices.Selected(true));
    }

    /// <summary>Sound generation uses the app base and sends no seed or step override by default.</summary>
    [Fact]
    public async Task GeneratesSoundWithDefaults()
    {
        SoundInventory model = new("stableaudio", "Stable Audio Open Small", 44100, 11.88, null);
        byte[] body = JsonSerializer.SerializeToUtf8Bytes([model], MediaJsonContext.Default.SoundInventoryArray);
        RecordingHandler list = RecordingHandler.Always(HttpStatusCode.OK, body, "application/json");
        Assert.Equal(model, Assert.Single(await Api(list).SoundModelsAsync(CancellationToken.None)));
        Assert.Equal("/audiolab/api/generation/sound", Assert.Single(list.Requests).Path);
        RecordingHandler handler = RecordingHandler.Always(HttpStatusCode.Created, Encoding.UTF8.GetBytes(Summary), "application/json");
        GenerateSound request = new SoundSettings().Request(model.Model, "Rain", 120);
        MediaSummary saved = await Api(handler).GenerateSoundAsync(request, CancellationToken.None);
        Assert.Equal("kick.wav", saved.Name);
        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal("/audiolab/api/generation/sound", sent.Path);
        Assert.Equal("""{"model":"stableaudio","prompt":"Rain","duration":5}""", Encoding.UTF8.GetString(sent.Body));
    }

    /// <summary>Inventory is a read below the app base, independent of project and model selection.</summary>
    [Fact]
    public async Task ListsLocalSpeechVoices()
    {
        SpeechVoice main = new("af_heart", "en-US");
        SpeechInventory inventory = new("kokoro", [main], null) { BlendVoices = [main, new SpeechVoice("bf_emma", "en-GB")] };
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(inventory, MediaJsonContext.Default.SpeechInventory);
        RecordingHandler handler = RecordingHandler.Always(HttpStatusCode.OK, body, "application/json");
        SpeechInventory result = await Api(handler).SpeechVoicesAsync();
        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, sent.Method);
        Assert.Equal("/audiolab/api/generation/speech", sent.Path);
        Assert.Equal(inventory.Voices[0], Assert.Single(result.Voices));
        Assert.Equal(inventory.BlendVoices, result.BlendVoices);
    }

    /// <summary>Speech options become typed engine inputs. A default request carries no override fields.</summary>
    [Fact]
    public async Task GeneratesWithOnlyNonDefaultOptions()
    {
        RecordingHandler handler = RecordingHandler.Always(HttpStatusCode.Created, Encoding.UTF8.GetBytes(Summary), "application/json");
        VoiceSettings options = new("af_heart");
        MediaSummary stored = await Api(handler).GenerateSpeechAsync(options.Request("kokoro", "Hi"), CancellationToken.None);
        Assert.Equal("kick.wav", stored.Name);
        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal("/audiolab/api/generation/speech", sent.Path);
        Assert.Equal("""{"model":"kokoro","text":"Hi","voice":"af_heart"}""", Encoding.UTF8.GetString(sent.Body));
        VoiceSettings mix = new("af_heart", "1.5", "bf_emma", "25");
        Assert.Null(mix.Error);
        Assert.Equal(new GenerateSpeech("kokoro", "Hi", "af_heart", 1.5, "bf_emma", 0.25), mix.Request("kokoro", "Hi"));
        Assert.NotNull((mix with { Percent = "100.1" }).Error);
        Assert.NotNull((mix with { Speed = "NaN" }).Error);
        Assert.NotNull((mix with { Speed = "0.24" }).Error);
    }

    private const string Summary =
        "{\"id\":\"m1\",\"name\":\"kick.wav\",\"kind\":\"audio\",\"format\":\"wav\",\"encoding\":\"pcm16\",\"duration\":1.5,"
        + "\"sampleRate\":44100,\"channels\":2,\"bytes\":264644,\"sha256\":\"0000000000000000000000000000000000000000000000000000000000000000\","
        + "\"created\":\"2026-11-22T10:00:00+00:00\"}";

    private static readonly Uri _site = new("http://audiolab.test/audiolab/");

    private static MediaApi Api(HttpMessageHandler handler)
    {
        return new MediaApi(new HttpClient(handler, false) { BaseAddress = _site }, new HttpClient(handler, false) { BaseAddress = _site });
    }

    /// <summary>Reading a whole clip needs no copy or installed model, even to view an older transcript.</summary>
    [Fact]
    public async Task WholeSpeechSourceReadsExistingMedia()
    {
        AudioClip clip = Song.Audio("take", 88, 1.5) with { Media = MediaId.From("m1") };
        RecordingHandler handler = RecordingHandler.Always(HttpStatusCode.OK, Encoding.UTF8.GetBytes(Summary), "application/json");
        MediaApi api = Api(handler);
        Assert.Equal("m1", (await api.SpeechSourceAsync(clip, CancellationToken.None)).Id);
        Assert.Equal("/audiolab/api/media/m1", Assert.Single(handler.Requests).Path);
        await Assert.ThrowsAsync<ApiException>(() => api.SpeechSourceAsync(clip with { Duration = 1 }, CancellationToken.None));
        Assert.All(handler.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    /// <summary>Use the project's one-sample tolerance on either side of the source duration, at the source rate.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public async Task WholeSpeechSourceHonorsTheSamplePeriod(int direction)
    {
        AudioClip clip = Song.Audio("take", 88, 1.5) with { Media = MediaId.From("m1") };
        RecordingHandler handler = RecordingHandler.Always(HttpStatusCode.OK, Encoding.UTF8.GetBytes(Summary), "application/json");
        MediaApi api = Api(handler);
        AudioClip within = clip with { Duration = 1.5 + direction / 44100.0 };
        AudioClip outside = clip with { Duration = 1.5 + direction * 1.01 / 44100 };
        Assert.Equal("m1", (await api.SpeechSourceAsync(within, CancellationToken.None)).Id);
        await Assert.ThrowsAsync<ApiException>(() => api.SpeechSourceAsync(outside, CancellationToken.None));
        Assert.All(handler.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    /// <summary>A missing saved model never leaves an unwanted WAV in the library.</summary>
    [Fact]
    public async Task MissingSpeechModelCostsNoQuota()
    {
        AudioClip clip = Song.Audio("take", 88, 12) with { TrimEnd = 1 };
        byte[] body = Encoding.UTF8.GetBytes("""{"model":"old","installed":["another"]}""");
        RecordingHandler handler = RecordingHandler.Always(HttpStatusCode.OK, body, "application/json");
        await Assert.ThrowsAsync<ApiException>(() => Api(handler).SpeechSourceAsync(clip, CancellationToken.None));
        Assert.Equal("/audiolab/api/transcription/speech-model", Assert.Single(handler.Requests).Path);
    }

    /// <summary>Either trim makes a different job target, even when the source already has a full transcript.</summary>
    [Theory]
    [InlineData(0, 1.5)]
    [InlineData(1.5, 0)]
    [InlineData(0.5, 1)]
    public async Task SpeechSourceIsTheVisibleSample(double offset, double trim)
    {
        AudioClip clip = Song.Audio("take", 88, 3) with { Offset = offset, TrimEnd = trim, Name = "A" };
        RecordingHandler handler = new(request => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(request.Method == HttpMethod.Get ? """{"model":"en","installed":["en"]}""" : Summary,
                Encoding.UTF8, "application/json")
        });
        MediaSummary target = await Api(handler).SpeechSourceAsync(clip, CancellationToken.None);
        Assert.Equal("m1", target.Id);
        Assert.NotEqual(clip.Media.Value, target.Id);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(HttpMethod.Post, handler.Requests[1].Method);
        Assert.Equal(FormattableString.Invariant($"/audiolab/api/media/media-take/excerpt?offset={offset}&length=1.5&name=A%20sample.wav"),
            handler.Requests[1].Path);
    }

    /// <summary>The saved model is not evidence of an installation. Opening settings never writes a choice.</summary>
    [Fact]
    public async Task SpeechModelListsAnUnavailableChoiceUnderTheBasePath()
    {
        byte[] body = Encoding.UTF8.GetBytes("""{"model":"old","installed":[]}""");
        RecordingHandler handler = RecordingHandler.Always(HttpStatusCode.OK, body, "application/json");
        SpeechModelStatus status = await Api(handler).SpeechModelAsync(CancellationToken.None);

        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, sent.Method);
        Assert.Equal("/audiolab/api/transcription/speech-model", sent.Path);
        Assert.Empty(sent.Body);
        Assert.Equal("old", status.Model);
        Assert.Empty(status.Installed);
    }

    /// <summary>The service receives the visible interval and the requested outputs under the current path base.</summary>
    [Fact]
    public async Task SeparateSendsTheSelectedPieceAndChecksTheReturnedParts()
    {
        AudioClip clip = Song.Audio("take", 88, 12) with { Offset = 1.25, TrimEnd = 3 };
        StemFiles files = new(new Dictionary<string, MediaSummary> { ["vocals"] = Song.Media("m1", "vocals.wav", 7.75) });
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(files, MediaJsonContext.Default.StemFiles);
        RecordingHandler handler = RecordingHandler.Always(HttpStatusCode.OK, body, "application/json");
        StemFiles saved = await Api(handler).SeparateAsync(clip, "htdemucs", ["vocals"], CancellationToken.None);
        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal("/audiolab/api/media/media-take/stems", sent.Path);
        StemRequest? request = JsonSerializer.Deserialize(sent.Body, MediaJsonContext.Default.StemRequest);
        Assert.NotNull(request);
        Assert.Equal(("htdemucs", 1.25, 7.75), (request.Model, request.Offset, request.Length));
        Assert.Equal(["vocals"], request.Outputs);
        Assert.Equal("m1", saved.Files["vocals"].Id);
        await Assert.ThrowsAsync<IOException>(() => Api(handler).SeparateAsync(clip, "htdemucs", ["vocals", "drums"], CancellationToken.None));
    }

    /// <summary>Reads the stem catalog under the current path base without sending local filenames.</summary>
    [Fact]
    public async Task ReadsStemModels()
    {
        StemModels reply = new(true, true, [new StemModel("model", ["voice", "music"], true)]);
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(reply, MediaJsonContext.Default.StemModels);
        RecordingHandler handler = RecordingHandler.Always(HttpStatusCode.OK, body, "application/json");
        StemModels result = await Api(handler).StemModelsAsync(CancellationToken.None);
        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, sent.Method);
        Assert.Equal("/audiolab/api/stems/models", sent.Path);
        StemModel model = Assert.Single(result.Models);
        Assert.Equal(reply.Models[0].Sources, model.Sources);
        Assert.True(model.CheckpointPresent);
    }

    /// <summary>The server returns the saved model and a fresh list in the same answer.</summary>
    [Fact]
    public async Task ChooseSpeechModelPutsOnlyTheChosenId()
    {
        byte[] body = Encoding.UTF8.GetBytes("""{"model":"speech:en","installed":["speech:en","other"]}""");
        RecordingHandler handler = RecordingHandler.Always(HttpStatusCode.OK, body, "application/json");
        SpeechModelStatus status = await Api(handler).ChooseSpeechModelAsync("speech:en", CancellationToken.None);

        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Put, sent.Method);
        Assert.Equal("/audiolab/api/transcription/speech-model", sent.Path);
        Assert.StartsWith("application/json", sent.ContentType, StringComparison.Ordinal);
        Assert.Equal("""{"model":"speech:en"}""", Encoding.UTF8.GetString(sent.Body));
        Assert.Equal("speech:en", status.Model);
        Assert.Contains("other", status.Installed);
    }

    /// <summary>Source language and task round trip with the model without changing automatic transcription.</summary>
    [Fact]
    public async Task SpeechOptionsTravelWithTheModel()
    {
        SpeechOptions options = new("fr", true);
        SpeechModelStatus reply = new("whisper:tiny", ["whisper:tiny"], false, options);
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(reply, TranscriptJsonContext.Default.SpeechModelStatus);
        RecordingHandler handler = RecordingHandler.Always(HttpStatusCode.OK, body, "application/json");
        SpeechModelStatus status = await Api(handler).ChooseSpeechOptionsAsync(reply.Model, options, CancellationToken.None);
        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Put, sent.Method);
        Assert.Equal("/audiolab/api/transcription/speech-model", sent.Path);
        SpeechModelChoice? choice = JsonSerializer.Deserialize(sent.Body, TranscriptJsonContext.Default.SpeechModelChoice);
        Assert.Equal(new SpeechModelChoice(reply.Model, options), choice);
        Assert.Equal(options, status.Options);
        Assert.False(status.Automatic);
    }

    /// <summary>The automatic setting uses the proxy prefix and a separate body, even without any installed model.</summary>
    [Fact]
    public async Task SettingAutomaticDoesNotSendAModelChoice()
    {
        SpeechModelStatus reply = new("speech:en", [], false);
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(reply, TranscriptJsonContext.Default.SpeechModelStatus);
        RecordingHandler handler = RecordingHandler.Always(HttpStatusCode.OK, body, "application/json");
        SpeechModelStatus status = await Api(handler).SetAutomaticAsync(false, CancellationToken.None);
        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Put, sent.Method);
        Assert.Equal("/audiolab/api/transcription/speech-model/automatic", sent.Path);
        Assert.False(JsonSerializer.Deserialize(sent.Body, TranscriptJsonContext.Default.AutomaticTranscription)!.Enabled);
        Assert.False(status.Automatic);
    }

    /// <summary>A removed model cannot be treated as a successful choice.</summary>
    [Fact]
    public async Task ChoosingAnUninstalledModelReportsTheRefusal()
    {
        RecordingHandler handler = RecordingHandler.Always(HttpStatusCode.UnprocessableEntity, [], "application/json");
        ApiException error = await Assert.ThrowsAsync<ApiException>(() => Api(handler).ChooseSpeechModelAsync("gone", CancellationToken.None));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, error.Status);
    }

    /// <summary>An incomplete response must not look like an empty model folder.</summary>
    [Fact]
    public async Task MissingInstalledListFailsTheRequest()
    {
        byte[] body = Encoding.UTF8.GetBytes("""{"model":"old"}""");
        RecordingHandler handler = RecordingHandler.Always(HttpStatusCode.OK, body, "application/json");
        await Assert.ThrowsAsync<ApiException>(() => Api(handler).SpeechModelAsync(CancellationToken.None));
    }

    /// <summary>An instrument bounce requests only the chosen track, under the configured path prefix.</summary>
    [Fact]
    public async Task BouncePostsTheInstrumentAndReturnsTheSavedFile()
    {
        RecordingHandler handler = RecordingHandler.Always(HttpStatusCode.Created, Encoding.UTF8.GetBytes(Summary), "application/json");
        MediaSummary saved = await Api(handler).BounceAsync(ProjectId.From("song"), TrackId.From("keys"), CancellationToken.None);

        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal("/audiolab/api/projects/song/export/instrument/keys", sent.Path);
        Assert.Equal(("m1", 1.5), (saved.Id, saved.Duration));
    }

    /// <summary>The print request carries the snapped destination and pass count under the configured base path.</summary>
    [Fact]
    public async Task RenderBeatPostsThePlacementAndReturnsTheSavedFile()
    {
        RecordingHandler handler = RecordingHandler.Always(HttpStatusCode.Created, Encoding.UTF8.GetBytes(Summary), "application/json");
        MediaSummary saved = await Api(handler).RenderBeatAsync(ProjectId.From("song"), 8.5, 2, CancellationToken.None);

        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal("/audiolab/api/projects/song/export/beat?start=8.5&repeats=2", sent.Path);
        Assert.Equal(("m1", 1.5), (saved.Id, saved.Duration));
    }

    /// <summary>The list is read from the route under the path prefix, with the count of records left out.</summary>
    [Fact]
    public async Task TheListIsReadFromTheRouteUnderThePathPrefix()
    {
        StubHandler handler = new(HttpStatusCode.OK, $"{{\"files\":[{Summary}],\"refused\":3}}");

        MediaListing listing = await Api(handler).ListAsync();

        Assert.Equal("/audiolab/api/media", handler.Requests.Single().Path);
        MediaSummary file = Assert.Single(listing.Files);
        Assert.Equal(("m1", 1.5, 44100, 2), (file.Id, file.Duration, file.SampleRate, file.Channels));
        Assert.Equal(3, listing.Refused);
    }

    /// <summary>The limits are read from their route, and a member this client does not know is refused like any other answer.</summary>
    [Fact]
    public async Task TheLimitsAreReadFromTheirRouteAndStrictly()
    {
        const string Limits = "{\"maxUploadBytes\":536870912,\"maxFiles\":5000,\"maxBytes\":21474836480,\"maxConcurrentUploads\":4,"
            + "\"files\":12,\"bytes\":83886080,\"filesRemaining\":4988,\"bytesRemaining\":21390950400,\"uploadsRunning\":1}";
        StubHandler handler = new(HttpStatusCode.OK, Limits);

        MediaLimits limits = await Api(handler).LimitsAsync();

        Assert.Equal("/audiolab/api/media/limits", handler.Requests.Single().Path);
        Assert.Equal((536870912L, 4988, 21390950400L), (limits.MaxUploadBytes, limits.FilesRemaining, limits.BytesRemaining));
        Assert.Equal(1, limits.UploadsRunning);
        StubHandler extra = new(HttpStatusCode.OK, Limits.Replace("{", "{\"owner\":\"u1\",", StringComparison.Ordinal));
        ApiException failure = await Assert.ThrowsAsync<ApiException>(() => Api(extra).LimitsAsync());
        Assert.Equal("The server answered with something this page cannot read.", failure.Message);
    }

    /// <summary>A summary keeps the duration the server measured exactly, since a clip must send it back verbatim.</summary>
    [Fact]
    public async Task ASummaryKeepsTheDurationExactly()
    {
        string exact = Summary.Replace("\"duration\":1.5", "\"duration\":0.30000000000000004", StringComparison.Ordinal);
        StubHandler handler = new(HttpStatusCode.OK, exact);

        MediaSummary file = await Api(handler).GetAsync("m1");

        Assert.Equal(0.30000000000000004, file.Duration);
        Assert.Equal("/audiolab/api/media/m1", handler.Requests.Single().Path);
    }

    /// <summary>Conforming uses a tempo ratio and the visible cut, independent of the clip's timeline start.</summary>
    [Fact]
    public async Task ConformPostsTheRatioAndCutUnderTheBasePath()
    {
        AudioClip clip = Song.Audio("take", 88, 12) with { Offset = 1.25, TrimEnd = 3, Name = "A & B" };
        RecordingHandler handler = RecordingHandler.Always(HttpStatusCode.Created, Encoding.UTF8.GetBytes(Summary), "application/json");
        MediaSummary saved = await Api(handler).ConformAsync(clip, 100, 125, CancellationToken.None);
        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal("/audiolab/api/media/media-take/conform?offset=1.25&length=7.75&name=A%20%26%20B%20125bpm.wav&rate=1.25", sent.Path);
        Assert.Equal("m1", saved.Id);
    }

    /// <summary>The browser sends source trims and an escaped label, never the timeline position or the source bytes.</summary>
    [Fact]
    public async Task ASampleUsesTheVisibleSourceInterval()
    {
        AudioClip clip = Song.Audio("take", 88, 12) with { Offset = 1.25, TrimEnd = 3, Name = "A & B" };
        RecordingHandler handler = RecordingHandler.Always(HttpStatusCode.Created, Encoding.UTF8.GetBytes(Summary), "application/json");
        MediaSummary saved = await Api(handler).SaveSampleAsync(clip, CancellationToken.None);
        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal("/audiolab/api/media/media-take/excerpt?offset=1.25&length=7.75&name=A%20%26%20B%20sample.wav", sent.Path);
        Assert.Equal("m1", saved.Id);
    }

    /// <summary>An upload sends the raw bytes as audio/wav with the name escaped in the query and the length announced.</summary>
    [Fact]
    public async Task AnUploadSendsTheRawBytesAsWavWithTheNameEscapedAndTheLengthAnnounced()
    {
        byte[] file = [.. Enumerable.Range(0, 300_000).Select(index => (byte)(index % 251))];
        RecordingHandler handler = RecordingHandler.Always(HttpStatusCode.Created, Encoding.UTF8.GetBytes(Summary), "application/json");
        List<UploadProgress> reports = [];

        MediaSummary created = await Api(handler).UploadAsync(
            "kick & snare #1.wav",
            new MemoryStream(file),
            file.Length,
            new SyncProgress(reports.Add));

        SentRequest sent = handler.Requests.Single();
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal("/audiolab/api/media?name=kick%20%26%20snare%20%231.wav", sent.Path);
        Assert.Equal("audio/wav", sent.ContentType);
        Assert.Equal(file.Length, sent.ContentLength);
        Assert.Equal(file, sent.Body);
        Assert.Equal("m1", created.Id);
        Assert.NotEmpty(reports);
        Assert.Equal(new UploadProgress(file.Length, file.Length), reports[^1]);
        Assert.Equal(reports.Select(report => report.BytesRead).Order(), reports.Select(report => report.BytesRead));
    }

    /// <summary>A connection that closes before any answer is an interruption that says a refusal may be the cause.</summary>
    [Fact]
    public async Task AConnectionThatClosesBeforeAnyAnswerIsAnInterruption()
    {
        RecordingHandler handler = new(_ => throw new HttpRequestException("Failed to fetch"));

        UploadInterruptedException failure = await Assert.ThrowsAsync<UploadInterruptedException>(
            () => Api(handler).UploadAsync("a.wav", new MemoryStream([1, 2, 3]), 3));

        Assert.Contains("too large", failure.Message, StringComparison.Ordinal);
        Assert.Equal(failure.Message, FailureText.Of(failure));
    }

    /// <summary>Each refusal of the media routes reaches the user with the server's own words.</summary>
    [Theory]
    [InlineData(HttpStatusCode.NotFound, "There is no such media file.")]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, "The file is larger than the 536870912 bytes the server accepts.")]
    [InlineData(HttpStatusCode.Conflict, "The file is still used by your project \"Song\"; remove it from your projects before deleting it.")]
    [InlineData(HttpStatusCode.TooManyRequests, "You already have 4 uploads running, the most allowed at once; wait for one to finish.")]
    [InlineData(HttpStatusCode.InsufficientStorage, "The server has no room left to store media.")]
    public async Task EachRefusalReachesTheUserWithTheServersOwnWords(HttpStatusCode status, string title)
    {
        StubHandler handler = new(status, $"{{\"title\":{JsonSerializer.Serialize(title)}}}", "application/problem+json");

        ApiException failure = await Assert.ThrowsAsync<ApiException>(() => Api(handler).DeleteAsync("m1"));

        Assert.Equal(status, failure.Status);
        Assert.Equal(title, failure.Message);
        Assert.Null(failure.RetryAfter);
    }

    /// <summary>A file that is not accepted says why, from the detail the server adds to its title.</summary>
    [Fact]
    public async Task AFileThatIsNotAcceptedSaysWhy()
    {
        StubHandler handler = new(
            HttpStatusCode.UnprocessableEntity,
            "{\"title\":\"The file is not accepted.\",\"detail\":\"The data chunk is cut short.\"}",
            "application/problem+json");

        ApiException failure = await Assert.ThrowsAsync<ApiException>(() => Api(handler).UploadAsync("a.wav", new MemoryStream([1]), 1));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, failure.Status);
        Assert.Equal("The file is not accepted. The data chunk is cut short.", failure.Message);
    }

    /// <summary>A 503 with a Retry-After says when to ask again, in the exception and in the sentence.</summary>
    [Theory]
    [InlineData("5", 5, "Try again in 5 s.")]
    [InlineData("0", 1, "Try again in 1 s.")]
    [InlineData("120", 120, "Try again in 2 min.")]
    [InlineData("999999", 3600, "Try again in 60 min.")]
    public async Task A503WithARetryAfterSaysWhenToAskAgain(string header, int seconds, string sentence)
    {
        StubHandler handler = new(
            HttpStatusCode.ServiceUnavailable,
            "{\"title\":\"The peaks are being rebuilt; ask again in a moment.\"}",
            "application/problem+json",
            ("Retry-After", header));

        ApiException failure = await Assert.ThrowsAsync<ApiException>(() => Api(handler).GetPeakHeaderAsync("m1"));

        Assert.Equal(TimeSpan.FromSeconds(seconds), failure.RetryAfter);
        Assert.Equal($"The peaks are being rebuilt; ask again in a moment. {sentence}", failure.Message);
    }

    /// <summary>A 503 without a Retry-After carries none, and a 429 with one keeps it.</summary>
    [Fact]
    public async Task ARetryAfterIsOnlyKeptWhenTheServerSendsOne()
    {
        StubHandler bare = new(HttpStatusCode.ServiceUnavailable, "{\"title\":\"The media store is not available; try again.\"}");
        StubHandler busy = new(HttpStatusCode.TooManyRequests, "{\"title\":\"Too many.\"}", "application/problem+json", ("Retry-After", "7"));

        ApiException none = await Assert.ThrowsAsync<ApiException>(() => Api(bare).ListAsync());
        ApiException seven = await Assert.ThrowsAsync<ApiException>(() => Api(busy).ListAsync());

        Assert.Null(none.RetryAfter);
        Assert.Equal(TimeSpan.FromSeconds(7), seven.RetryAfter);
    }

    /// <summary>The header and one level are each asked for as a range of the peak file and read with the Core reader.</summary>
    [Fact]
    public async Task TheHeaderAndOneLevelAreEachAskedForAsARangeAndReadWithCoresReader()
    {
        PeakBuilder builder = new(1, 44100);
        builder.AddFrames(Enumerable.Range(0, 5000).Select(frame => (frame % 50) / 100f).ToArray());
        byte[] file = PeakFile.Write(builder.Build());
        RecordingHandler handler = new(request =>
        {
            System.Net.Http.Headers.RangeItemHeaderValue range = request.Headers.Range!.Ranges.Single();
            int from = (int)range.From!.Value;
            int to = (int)Math.Min(range.To!.Value, file.Length - 1);
            return new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(file[from..(to + 1)]) };
        });

        PeakHeader header = await Api(handler).GetPeakHeaderAsync("m1");
        PeakLevel level = await Api(handler).GetPeakLevelAsync("m1", header, 1);

        Assert.Equal("/audiolab/api/media/m1/peaks", handler.Requests[0].Path);
        Assert.Equal("bytes=0-151", handler.Requests[0].Range);
        (long offset, long length) = PeakFile.LevelRange(header, 1);
        Assert.Equal($"bytes={offset}-{offset + length - 1}", handler.Requests[1].Range);
        Assert.Equal((1, 44100, 5000L), (header.Channels, header.SampleRate, header.Frames));
        Assert.Equal(256, level.FramesPerPeak);
        Assert.True(PeakFile.Read(file).Levels[1].Values.SequenceEqual(level.Values));
    }

    /// <summary>Bytes that are not a peak file, or a level of the wrong length, are an api exception.</summary>
    [Fact]
    public async Task BytesThatAreNotAPeakFileAreAnApiException()
    {
        RecordingHandler bad = RecordingHandler.Always(HttpStatusCode.PartialContent, [1, 2, 3], PeakFile.MediaType);
        PeakBuilder builder = new(1, 44100);
        builder.AddFrames(new float[5000]);
        PeakHeader header = PeakFile.ReadHeader(PeakFile.Write(builder.Build()));

        ApiException head = await Assert.ThrowsAsync<ApiException>(() => Api(bad).GetPeakHeaderAsync("m1"));
        ApiException level = await Assert.ThrowsAsync<ApiException>(() => Api(bad).GetPeakLevelAsync("m1", header, 1));

        Assert.Equal("The server sent peaks this page cannot read.", head.Message);
        Assert.Equal("The server sent peaks this page cannot read.", level.Message);
    }

    /// <summary>An answer that is not a listing is an api exception and not a parser error.</summary>
    [Theory]
    [InlineData("<html>bad gateway</html>")]
    [InlineData("{\"files\":null,\"refused\":0}")]
    [InlineData("null")]
    public async Task AnAnswerThatIsNotAListingIsAnApiException(string body)
    {
        StubHandler handler = new(HttpStatusCode.OK, body);

        ApiException failure = await Assert.ThrowsAsync<ApiException>(() => Api(handler).ListAsync());

        Assert.StartsWith("The server answered with", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>A delete names the file in the address, escaped.</summary>
    [Fact]
    public async Task ADeleteNamesTheFileInTheAddress()
    {
        StubHandler handler = new(HttpStatusCode.NoContent, string.Empty);

        await Api(handler).DeleteAsync("m 2");

        Assert.Equal(HttpMethod.Delete, handler.Requests.Single().Method);
        Assert.Equal("/audiolab/api/media/m%202", handler.Requests.Single().Path);
    }

    private sealed class SyncProgress(Action<UploadProgress> report) : IProgress<UploadProgress>
    {
        public void Report(UploadProgress value) => report(value);
    }
}
