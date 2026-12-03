using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using AudioLab.Audio.Tests.Support;
using AudioLab.Core.Model;
using AudioLab.Server.Decoding;
using AudioLab.Server.Media;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AudioLab.Server.Tests;

public sealed class DecodedUploadTests
{
    private const string Mp3 = "audio/mpeg";
    private const string Wav = "audio/wav";
    private static readonly byte[] _compressedFile = "not really an mp3, the fake decoder decides"u8.ToArray();

    private static Task<RunningServer> StartInstalledAsync(FakeDecoderLauncher launcher, Dictionary<string, string?>? settings = null)
    {
        byte[] archive = DecoderTestSupport.Archive(DecoderTestSupport.Binary);
        DecoderBuild build = DecoderTestSupport.BuildFor(archive, DecoderTestSupport.Binary);
        return InstalledAsync(build, launcher, settings);
    }

    private static async Task<RunningServer> InstalledAsync(DecoderBuild build, FakeDecoderLauncher launcher, Dictionary<string, string?>? settings)
    {
        RunningServer server = await DecoderTestSupport.StartAsync(build, new FakeDecoderDownloader(), launcher, settings);
        DecoderTestSupport.PlaceBinary(server, build, DecoderTestSupport.Binary);
        return server;
    }

    private static Dictionary<string, string?> TimeLimit(string time) => new() { ["AudioLab:Decoder:Timeout"] = time };

    [Theory]
    [InlineData("audio/mpeg", "mp3")]
    [InlineData("audio/mp3", "mp3")]
    [InlineData("audio/mp4", "mov")]
    [InlineData("audio/x-m4a", "mov")]
    [InlineData("audio/flac", "flac")]
    [InlineData("audio/ogg", "ogg")]
    [InlineData("AUDIO/MPEG", "mp3")]
    [InlineData("text/plain", null)]
    public void EachCompressedTypeIsReadWithItsOwnDemuxerOnly(string mediaType, string? demuxer)
    {
        Assert.Equal(demuxer, DecodedUploadService.DemuxerFor(mediaType));
    }

    [Fact]
    public async Task ADecodedFileIsStoredAsWav()
    {
        FakeDecoderLauncher launcher = new() { Behaviour = FakeDecoderLauncher.Mode.Succeed };
        await using RunningServer server = await StartInstalledAsync(launcher);

        using HttpResponseMessage response = await DecoderTestSupport.UploadAsync(server, _compressedFile, "song.mp3", Mp3);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(1, launcher.Starts);
        Assert.Empty(DecoderTestSupport.TempFiles(server));
    }

    [Fact]
    public async Task AnUploadIsReadWithOnlyTheDemuxerItsContentTypeNames()
    {
        FakeDecoderLauncher launcher = new() { Behaviour = FakeDecoderLauncher.Mode.Succeed };
        await using RunningServer server = await StartInstalledAsync(launcher);

        using HttpResponseMessage response = await DecoderTestSupport.UploadAsync(server, _compressedFile, "song.mp3", Mp3);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        int at = launcher.LastArguments.ToList().IndexOf("-format_whitelist");
        Assert.True(at >= 0);
        Assert.Equal("mp3", launcher.LastArguments[at + 1]);
        Assert.True(at < launcher.LastArguments.ToList().IndexOf("-i"), "the whitelist must come before the input");
    }

    [Fact]
    public async Task AFileTheDecoderRefusesIsRefusedAndLeavesNoTempFiles()
    {
        // A concat list sent as audio/mpeg: the decoder is given the mp3 demuxer only, and reads nothing from it. The fake stands in
        // for that refusal with a failed exit; the argument check above shows the demuxer the real run is given.
        FakeDecoderLauncher launcher = new() { Behaviour = FakeDecoderLauncher.Mode.Fail };
        await using RunningServer server = await StartInstalledAsync(launcher);
        byte[] concat = "ffconcat version 1.0\nfile '/etc/hosts'\n"u8.ToArray();

        using HttpResponseMessage response = await DecoderTestSupport.UploadAsync(server, concat, "list.mp3", Mp3);

        // The fake is not ffmpeg, so this asserts the whitelist that a real ffmpeg is given; the refusal here is the fake's exit.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        int at = launcher.LastArguments.ToList().IndexOf("-format_whitelist");
        Assert.True(at >= 0, "the process was not given a demuxer whitelist");
        Assert.Equal("mp3", launcher.LastArguments[at + 1]);
        Assert.Empty(DecoderTestSupport.TempFiles(server));
    }

    [Fact]
    public async Task MalformedCompressedFileIsRefusedAndLeavesNoTempFiles()
    {
        FakeDecoderLauncher launcher = new() { Behaviour = FakeDecoderLauncher.Mode.Fail };
        await using RunningServer server = await StartInstalledAsync(launcher);

        using HttpResponseMessage response = await DecoderTestSupport.UploadAsync(server, _compressedFile, "broken.mp3", Mp3);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("not audio the server can read", await response.Content.ReadAsStringAsync());
        Assert.Equal(1, launcher.Starts);
        Assert.Empty(DecoderTestSupport.TempFiles(server));
    }

    [Fact]
    public async Task ADecodeThatRunsPastItsTimeLimitKillsTheRealProcessAndRemovesItsTempFiles()
    {
        FakeDecoderLauncher launcher = new() { Behaviour = FakeDecoderLauncher.Mode.HangProcess };
        await using RunningServer server = await StartInstalledAsync(launcher, TimeLimit("00:00:01"));

        using HttpResponseMessage response = await DecoderTestSupport.UploadAsync(server, _compressedFile, "slow.mp3", Mp3);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("took longer", await response.Content.ReadAsStringAsync());
        Assert.Equal(1, launcher.Kills);
        int pid = Assert.IsType<int>(launcher.SpawnedProcessId);
        // A process that is still running would be found here; the kill has to have ended it, not only marked it.
        Assert.ThrowsAny<ArgumentException>(() => Process.GetProcessById(pid));
        Assert.Empty(DecoderTestSupport.TempFiles(server));
    }

    [Fact]
    public async Task ASilentlyHungDecodeIsRefusedAtItsTimeLimit()
    {
        FakeDecoderLauncher launcher = new() { Behaviour = FakeDecoderLauncher.Mode.Hang };
        await using RunningServer server = await StartInstalledAsync(launcher, TimeLimit("00:00:01"));

        using HttpResponseMessage response = await DecoderTestSupport.UploadAsync(server, _compressedFile, "slow.mp3", Mp3);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(1, launcher.Kills);
        Assert.Empty(DecoderTestSupport.TempFiles(server));
    }

    [Fact]
    public async Task ACancelledUploadKillsItsDecodeRemovesItsTempFilesAndFreesItsPlace()
    {
        FakeDecoderLauncher launcher = new() { Behaviour = FakeDecoderLauncher.Mode.Hang };
        await using RunningServer server = await StartInstalledAsync(launcher, TimeLimit("00:00:30"));
        using CancellationTokenSource cancel = new();
        ByteArrayContent content = new(_compressedFile);
        content.Headers.ContentType = new MediaTypeHeaderValue(Mp3);
        using HttpRequestMessage request = DecoderTestSupport.Request(HttpMethod.Post, "/api/media?name=cut.mp3", "alice", content);
        Task<HttpResponseMessage> upload = server.Client.SendAsync(request, cancel.Token);
        while (launcher.Starts == 0)
        {
            await Task.Delay(10);
        }
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => upload);

        // The server ends the decode when the request ends, so the kill and the removal of the temporary files come a moment later.
        for (int wait = 0; wait < 500 && (launcher.Kills == 0 || DecoderTestSupport.TempFiles(server).Length > 0); wait++)
        {
            await Task.Delay(20);
        }
        Assert.Equal(1, launcher.Kills);
        Assert.Empty(DecoderTestSupport.TempFiles(server));

        // The place the cancelled decode held is free again, so the user's next upload is not refused.
        launcher.Behaviour = FakeDecoderLauncher.Mode.Succeed;
        using HttpResponseMessage next = await DecoderTestSupport.UploadAsync(server, _compressedFile, "next.mp3", Mp3);
        Assert.Equal(HttpStatusCode.Created, next.StatusCode);
    }

    [Fact]
    public async Task ACancelledDecodeFinishesItsPipeReadsBeforeItDisposesTheProcess()
    {
        FakeDecoderLauncher launcher = new() { Behaviour = FakeDecoderLauncher.Mode.HangHoldingPipes };
        await using RunningServer server = await StartInstalledAsync(launcher, TimeLimit("00:00:30"));
        FfmpegDecoder decoder = server.Services.GetRequiredService<FfmpegDecoder>();
        string temp = server.Services.GetRequiredService<DecoderLocation>().TempFolder;
        using CancellationTokenSource cancel = new();

        Task decode = decoder.DecodeAsync("ffmpeg", "mp3", Path.Combine(temp, "in.src"), Path.Combine(temp, "out.wav"), 1024 * 1024, cancel.Token);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => decode);

        // The kill closes the pipes; their reads must have finished before the process and its pipes were disposed.
        Assert.Equal(1, launcher.Kills);
        Assert.Equal(2, launcher.Pipes.Count);
        Assert.All(launcher.Pipes, pipe => Assert.True(pipe.Disposed));
        Assert.All(launcher.Pipes, pipe => Assert.False(pipe.ReadPendingAtDispose));
    }

    [Fact]
    public async Task TheLoggedStderrExcerptHasNoSeparatorOrFormatCharacters()
    {
        // A line and paragraph separator, a right-to-left override, a zero-width space and a C1 next-line control.
        FakeDecoderLauncher launcher = new()
        {
            Behaviour = FakeDecoderLauncher.Mode.Fail,
            FailStderr = "bad\u2028line\u2029next\u202Eevil\u200Bzero\u0085end",
        };
        List<string> messages = [];
        byte[] archive = DecoderTestSupport.Archive(DecoderTestSupport.Binary);
        DecoderBuild build = DecoderTestSupport.BuildFor(archive, DecoderTestSupport.Binary);
        await using RunningServer server = await DecoderTestSupport.StartAsync(
            build,
            new FakeDecoderDownloader(),
            launcher,
            extra: services => services.AddSingleton<ILogger<FfmpegDecoder>>(new CapturingLogger<FfmpegDecoder>(messages)));
        DecoderTestSupport.PlaceBinary(server, build, DecoderTestSupport.Binary);

        using HttpResponseMessage response = await DecoderTestSupport.UploadAsync(server, _compressedFile, "odd.mp3", Mp3);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        string logged = Assert.Single(messages, message => message.StartsWith("Decode exited", StringComparison.Ordinal));
        Assert.Contains("stderr: bad line next evil zero end (kept", logged, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUploadThatArrivesTooSlowlyIsStoppedAtTheSpoolDeadlineAndFreesItsSlot()
    {
        FakeDecoderLauncher launcher = new();
        await using RunningServer server = await StartInstalledAsync(launcher, new() { ["AudioLab:Decoder:SpoolTimeout"] = "00:00:01" });
        DecodedUploadService uploads = server.Services.GetRequiredService<DecodedUploadService>();

        MediaRejectedException refused = await Assert.ThrowsAsync<MediaRejectedException>(
            () => uploads.UploadAsync(Users.Alice, Mp3, "slow.mp3", new StallingStream(_compressedFile), null, CancellationToken.None));

        Assert.Contains("took longer to arrive", refused.Message, StringComparison.Ordinal);
        Assert.Equal(0, launcher.Starts);
        Assert.Empty(DecoderTestSupport.TempFiles(server));
        // The slot the slow upload held is free again.
        MediaRecord stored = await uploads.UploadAsync(Users.Alice, Mp3, "next.mp3", new MemoryStream(_compressedFile), null, CancellationToken.None);
        Assert.Equal("next.mp3", stored.Name);
    }

    [Fact]
    public async Task AHostileFileNameIsKeptAsDataAndNeverReachesADecoderPath()
    {
        FakeDecoderLauncher launcher = new();
        await using RunningServer server = await StartInstalledAsync(launcher);

        using HttpResponseMessage response = await DecoderTestSupport.UploadAsync(server, _compressedFile, "../../escape.mp3", Mp3);

        // The name is a label on the media only. The decoder is given fixed temporary paths, so it never sees the name.
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(1, launcher.Starts);
        Assert.DoesNotContain(launcher.LastArguments, argument => argument.Contains("escape", StringComparison.Ordinal));
        Assert.Empty(Directory.GetFiles(server.StoreFolder, "escape*", SearchOption.AllDirectories));
        Assert.Empty(DecoderTestSupport.TempFiles(server));
    }

    [Fact]
    public async Task AnotherUsersHungDecodeDoesNotRefuseTheirUploads()
    {
        FakeDecoderLauncher launcher = new() { Behaviour = FakeDecoderLauncher.Mode.Hang };
        await using RunningServer server = await StartInstalledAsync(launcher, TimeLimit("00:00:02"));

        Task<HttpResponseMessage> mallory = DecoderTestSupport.UploadAsync(server, _compressedFile, "bad.mp3", Mp3, user: "mallory");
        Task<HttpResponseMessage> wav = DecoderTestSupport.UploadAsync(server, TestWav.Build(SampleEncoding.Pcm16, 2, 48000, 24000), "ok.wav", Wav);
        Task<HttpResponseMessage> alice = DecoderTestSupport.UploadAsync(server, _compressedFile, "good.mp3", Mp3);
        using HttpResponseMessage malloryAnswer = await mallory;
        using HttpResponseMessage wavAnswer = await wav;
        using HttpResponseMessage aliceAnswer = await alice;

        // Each user has one decode slot and the server two, so alice's decode runs beside mallory's and is not refused as busy.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, malloryAnswer.StatusCode);
        Assert.Equal(HttpStatusCode.Created, wavAnswer.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, aliceAnswer.StatusCode);
        Assert.Empty(DecoderTestSupport.TempFiles(server));
    }

    [Fact]
    public async Task FiftyParallelCompressedUploadsOfOneUserDecodeOneAtATime()
    {
        FakeDecoderLauncher launcher = new() { Behaviour = FakeDecoderLauncher.Mode.Hang };
        await using RunningServer server = await StartInstalledAsync(launcher, TimeLimit("00:00:05"));

        Task<HttpResponseMessage>[] uploads = Enumerable.Range(0, 50)
            .Select(_ => DecoderTestSupport.UploadAsync(server, _compressedFile, "burst.mp3", Mp3))
            .ToArray();
        HttpResponseMessage[] answers = await Task.WhenAll(uploads);

        // Refused requests are answered before they spool, so the one decode that runs is the only file the server writes.
        Assert.Equal(1, launcher.Starts);
        Assert.Equal(1, server.Services.GetRequiredService<DecodedUploadService>().SpoolCount);
        Assert.Equal(49, answers.Count(answer => answer.StatusCode == HttpStatusCode.TooManyRequests));
        Assert.Empty(DecoderTestSupport.TempFiles(server));
        foreach (HttpResponseMessage answer in answers)
        {
            answer.Dispose();
        }
    }

    [Fact]
    public async Task TwoDecodesOfTwoUsersNeverShareAPathOfEitherKind()
    {
        FakeDecoderLauncher launcher = new() { Behaviour = FakeDecoderLauncher.Mode.Hang };
        await using RunningServer server = await StartInstalledAsync(launcher, TimeLimit("00:00:03"));

        Task<HttpResponseMessage> alice = DecoderTestSupport.UploadAsync(server, _compressedFile, "alice.mp3", Mp3, "alice");
        Task<HttpResponseMessage> bob = DecoderTestSupport.UploadAsync(server, _compressedFile, "bob.mp3", Mp3, "bob");
        while (launcher.Starts < 2)
        {
            await Task.Delay(10);
        }

        Assert.NotEqual(InputOf(launcher.Calls[0]), InputOf(launcher.Calls[1]));
        Assert.NotEqual(launcher.Calls[0][^1], launcher.Calls[1][^1]);
        using HttpResponseMessage aliceAnswer = await alice;
        using HttpResponseMessage bobAnswer = await bob;
        Assert.Equal(HttpStatusCode.UnprocessableEntity, aliceAnswer.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, bobAnswer.StatusCode);
        Assert.Empty(DecoderTestSupport.TempFiles(server));
    }

    [Fact]
    public async Task TheStartSweepRemovesALeftoverOfAnInterruptedRun()
    {
        FakeDecoderLauncher launcher = new();
        await using RunningServer server = await StartInstalledAsync(launcher);
        string leftover = Path.Combine(server.Services.GetRequiredService<DecoderLocation>().TempFolder, "crashed.src");
        await File.WriteAllBytesAsync(leftover, [1, 2, 3]);

        foreach (IHostedService hosted in server.Services.GetServices<IHostedService>())
        {
            if (hosted is DecoderSweep)
            {
                await hosted.StartAsync(CancellationToken.None);
            }
        }

        Assert.False(File.Exists(leftover));
        Assert.Equal(0, launcher.Starts);
    }

    [Fact]
    public async Task TheDecoderIsGivenTheFixedArgumentsAndOnlyTheDemuxerOfTheUpload()
    {
        FakeDecoderLauncher launcher = new();
        await using RunningServer server = await StartInstalledAsync(launcher);

        using HttpResponseMessage response = await DecoderTestSupport.UploadAsync(server, _compressedFile, "song.mp3", Mp3);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        List<string> arguments = launcher.LastArguments.ToList();
        string input = InputOf(arguments);
        string output = arguments[^1];
        Assert.EndsWith(".src", input);
        Assert.EndsWith(".wav", output);
        string[] expected =
        [
            "-nostdin", "-hide_banner", "-loglevel", "error", "-protocol_whitelist", "file", "-format_whitelist", "mp3", "-y",
            "-i", input, "-map", "0:a:0", "-vn", "-sn", "-dn", "-map_metadata", "-1", "-ac", "2", "-ar", "48000", "-c:a", "pcm_s16le",
            "-f", "wav", output,
        ];
        Assert.Equal(expected, arguments);
    }

    [Theory]
    [InlineData("audio/mpeg", "mp3")]
    [InlineData("audio/mp4", "mov")]
    [InlineData("audio/x-m4a", "mov")]
    [InlineData("audio/flac", "flac")]
    [InlineData("audio/ogg", "ogg")]
    public async Task EachCompressedTypeReachesTheDecoderWithItsOwnDemuxerThroughTheRoute(string type, string demuxer)
    {
        FakeDecoderLauncher launcher = new();
        await using RunningServer server = await StartInstalledAsync(launcher);

        using HttpResponseMessage response = await DecoderTestSupport.UploadAsync(server, _compressedFile, "clip", type);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        List<string> arguments = launcher.LastArguments.ToList();
        Assert.Equal(demuxer, arguments[arguments.IndexOf("-format_whitelist") + 1]);
    }

    private static string InputOf(IReadOnlyList<string> arguments) => arguments[arguments.ToList().IndexOf("-i") + 1];

    [Fact]
    public async Task AUploadThatArrivesWhileAnotherDecodesIsRefusedWith429()
    {
        FakeDecoderLauncher launcher = new() { Behaviour = FakeDecoderLauncher.Mode.Hang };
        await using RunningServer server = await StartInstalledAsync(launcher, TimeLimit("00:00:03"));

        Task<HttpResponseMessage> first = DecoderTestSupport.UploadAsync(server, _compressedFile, "first.mp3", Mp3);
        while (launcher.Starts == 0)
        {
            await Task.Delay(10);
        }
        using HttpResponseMessage second = await DecoderTestSupport.UploadAsync(server, _compressedFile, "second.mp3", Mp3);
        using HttpResponseMessage firstAnswer = await first;

        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, firstAnswer.StatusCode);
        Assert.Equal(1, launcher.Starts);
    }

    [Fact]
    public async Task ACompressedFileOverTheInputLimitIsRefusedWith413BeforeItIsWritten()
    {
        FakeDecoderLauncher launcher = new();
        Dictionary<string, string?> settings = new() { ["AudioLab:Decoder:MaxInputBytes"] = "1024" };
        await using RunningServer server = await StartInstalledAsync(launcher, settings);

        using HttpResponseMessage response = await DecoderTestSupport.UploadAsync(server, new byte[4096], "big.mp3", Mp3);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(0, launcher.Starts);
        Assert.Empty(DecoderTestSupport.TempFiles(server));
    }

    [Fact]
    public async Task ADecodedFileOverTheUploadLimitIsStoppedByTheDecoderAfterItExits()
    {
        // The fake writes past the limit and exits at once, so only the check after the exit can see it. The decoder stops the decode
        // itself, and the log says so, before the media service would have judged the size.
        FakeDecoderLauncher launcher = new() { Behaviour = FakeDecoderLauncher.Mode.Succeed };
        List<string> messages = [];
        byte[] archive = DecoderTestSupport.Archive(DecoderTestSupport.Binary);
        DecoderBuild build = DecoderTestSupport.BuildFor(archive, DecoderTestSupport.Binary);
        Dictionary<string, string?> settings = new() { ["AudioLab:Media:MaxUploadBytes"] = "1024" };
        await using RunningServer server = await DecoderTestSupport.StartAsync(
            build,
            new FakeDecoderDownloader(),
            launcher,
            settings,
            services => services.AddSingleton<ILogger<FfmpegDecoder>>(new CapturingLogger<FfmpegDecoder>(messages)));
        DecoderTestSupport.PlaceBinary(server, build, DecoderTestSupport.Binary);

        using HttpResponseMessage response = await DecoderTestSupport.UploadAsync(server, _compressedFile, "long.mp3", Mp3);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Single(messages, message => message == "Decode was stopped: the output limit");
        Assert.Empty(DecoderTestSupport.TempFiles(server));
    }

    [Fact]
    public async Task DecoderOutputThatIsNotWavIsRefusedWith422()
    {
        FakeDecoderLauncher launcher = new() { Behaviour = FakeDecoderLauncher.Mode.InvalidWav };
        await using RunningServer server = await StartInstalledAsync(launcher);

        using HttpResponseMessage response = await DecoderTestSupport.UploadAsync(server, _compressedFile, "odd.mp3", Mp3);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Empty(DecoderTestSupport.TempFiles(server));
    }

    [Fact]
    public async Task AFloodOfStderrIsReadAndOnlyAShortExcerptIsLogged()
    {
        FakeDecoderLauncher launcher = new() { Behaviour = FakeDecoderLauncher.Mode.NoisyStderr };
        List<string> messages = [];
        byte[] archive = DecoderTestSupport.Archive(DecoderTestSupport.Binary);
        DecoderBuild build = DecoderTestSupport.BuildFor(archive, DecoderTestSupport.Binary);
        await using RunningServer server = await DecoderTestSupport.StartAsync(
            build,
            new FakeDecoderDownloader(),
            launcher,
            new Dictionary<string, string?> { ["AudioLab:Decoder:Timeout"] = "00:00:10", ["AudioLab:Decoder:StderrCapBytes"] = "1024" },
            services => services.AddSingleton<ILogger<FfmpegDecoder>>(new CapturingLogger<FfmpegDecoder>(messages)));
        DecoderTestSupport.PlaceBinary(server, build, DecoderTestSupport.Binary);

        using HttpResponseMessage response = await DecoderTestSupport.UploadAsync(server, _compressedFile, "noisy.mp3", Mp3);

        // The read keeps going to the end of the error output, so the process never blocks; the log gets 200 characters of it.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Empty(DecoderTestSupport.TempFiles(server));
        string logged = Assert.Single(messages, message => message.StartsWith("Decode exited", StringComparison.Ordinal));
        // The log has 200 characters of what was kept. It also says how much was kept: a read with no cap keeps all 200 KiB.
        Assert.Contains($"stderr: {new string('e', 200)} (kept 1024 of 204800 bytes)", logged, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('e', 201), logged, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CompressedUploadIsRefusedWithItsReasonWhenNoDecoderIsInstalled()
    {
        FakeDecoderLauncher launcher = new();
        byte[] archive = DecoderTestSupport.Archive(DecoderTestSupport.Binary);
        DecoderBuild build = DecoderTestSupport.BuildFor(archive, DecoderTestSupport.Binary);
        await using RunningServer server = await DecoderTestSupport.StartAsync(build, new FakeDecoderDownloader(), launcher);

        using HttpResponseMessage response = await DecoderTestSupport.UploadAsync(server, _compressedFile, "song.mp3", Mp3);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        // This is the shared door: the install is refused here, so the answer says to upload WAV instead.
        Assert.Contains("cannot be installed here", await response.Content.ReadAsStringAsync());
        Assert.Equal(0, launcher.Starts);
    }

    [Fact]
    public async Task OnAServerThatDoesNotOfferTheInstallTheRefusalSaysToUploadWav()
    {
        FakeDecoderLauncher launcher = new();
        byte[] archive = DecoderTestSupport.Archive(DecoderTestSupport.Binary);
        DecoderBuild build = DecoderTestSupport.BuildFor(archive, DecoderTestSupport.Binary);
        Dictionary<string, string?> settings = new() { ["AudioLab:Decoder:InstallEnabled"] = "false" };
        await using RunningServer server = await DecoderTestSupport.StartAsync(build, new FakeDecoderDownloader(), launcher, settings);

        using HttpResponseMessage response = await DecoderTestSupport.UploadAsync(server, _compressedFile, "song.mp3", Mp3);

        // Without the install button on this server, the refusal must not send the user to it.
        string body = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("cannot be installed here", body);
        Assert.DoesNotContain("Install audio decoder", body);
        Assert.Equal(0, launcher.Starts);
    }

    [Fact]
    public async Task OnAPlatformWithNoBuildTheRefusalSaysTheDecoderIsNotAvailable()
    {
        FakeDecoderLauncher launcher = new();
        await using RunningServer server = await DecoderTestSupport.StartAsync(null, new FakeDecoderDownloader(), launcher);

        using HttpResponseMessage response = await DecoderTestSupport.UploadAsync(server, _compressedFile, "song.mp3", Mp3);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync();
        Assert.Contains("not available on this system", body);
        Assert.DoesNotContain("Install audio decoder", body);
        Assert.Equal(0, launcher.Starts);
    }

    [Fact]
    public async Task ABinaryReplacedWithTheSameSizeAndTimeIsRefusedBeforeItRuns()
    {
        FakeDecoderLauncher launcher = new();
        byte[] archive = DecoderTestSupport.Archive(DecoderTestSupport.Binary);
        DecoderBuild build = DecoderTestSupport.BuildFor(archive, DecoderTestSupport.Binary);
        await using RunningServer server = await DecoderTestSupport.StartAsync(build, new FakeDecoderDownloader(), launcher);
        DecoderTestSupport.PlaceBinary(server, build, DecoderTestSupport.Binary);
        using (HttpResponseMessage good = await DecoderTestSupport.UploadAsync(server, _compressedFile, "good.mp3", Mp3))
        {
            Assert.Equal(HttpStatusCode.Created, good.StatusCode);
        }
        string path = DecoderTestSupport.BinaryPath(server, build);
        DateTime written = File.GetLastWriteTimeUtc(path);

        // Same length, same write time, different bytes: only a hash on every decode sees the change.
        DecoderTestSupport.PlaceBinary(server, build, Enumerable.Repeat((byte)'x', DecoderTestSupport.Binary.Length).ToArray());
        File.SetLastWriteTimeUtc(path, written);
        using HttpResponseMessage response = await DecoderTestSupport.UploadAsync(server, _compressedFile, "song.mp3", Mp3);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("does not match its pinned checksum", await response.Content.ReadAsStringAsync());
        Assert.Equal(1, launcher.Starts);
    }

    [Fact]
    public async Task AMissingTemporaryFolderIsARefusalWithItsReasonNotAServerError()
    {
        FakeDecoderLauncher launcher = new();
        await using RunningServer server = await StartInstalledAsync(launcher);
        string temp = server.Services.GetRequiredService<DecoderLocation>().TempFolder;
        Directory.Delete(temp, recursive: true);
        // A file where the folder belongs: the folder cannot be made again, so the refusal must come from the check, not from a retry.
        File.WriteAllText(temp, "not a folder");

        using HttpResponseMessage response = await DecoderTestSupport.UploadAsync(server, _compressedFile, "song.mp3", Mp3);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("temporary folder", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(0, launcher.Starts);
    }

    // Sends its bytes, then waits for more that never come until the read is cancelled, as a client that stops sending does.
    private sealed class StallingStream(byte[] bytes) : Stream
    {
        private bool _sent;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!_sent)
            {
                _sent = true;
                bytes.CopyTo(buffer);
                return bytes.Length;
            }
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
