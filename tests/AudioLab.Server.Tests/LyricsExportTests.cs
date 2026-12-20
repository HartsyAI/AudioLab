using System.Net;
using System.Text;
using AudioLab.Audio.Tests.Support;
using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Server.Doors;
using AudioLab.Server.Services;
using static AudioLab.Server.Tests.ExportTestSupport;

namespace AudioLab.Server.Tests;

public sealed class LyricsExportTests
{
    private static AudioClip Source(params LyricWord[] words) => new()
    {
        Id = ClipId.From("voice"),
        Name = "Vocal",
        Media = MediaId.From("song"),
        Duration = 8,
        Start = 59.999,
        Offset = 2,
        TrimEnd = 3,
        Gain = 1,
        FadeIn = 0,
        FadeOut = 0,
        Muted = true,
        Meta = new ClipMeta { Lyrics = new ClipLyrics { Text = "un été\nici", Words = new ValueList<LyricWord>(words) } },
    };

    [Fact]
    public void AQuietOriginalExportsOnlyItsVisibleWordsInTimelineOrderWithMinuteCarry()
    {
        AudioClip clip = Source(
            new("before", 1, 2, 0),
            new("été", 2.501, 3, 1),
            new("un", 1.8, 2.5, 1),
            new("unsure", 3, 3.5, 1, true),
            new("ici", 4, 6, 2),
            new("after", 5, 6, 3));

        string lrc = Encoding.UTF8.GetString(LyricsFile.Write(clip, false));
        Assert.Equal("[01:00.00]<01:00.00>un <01:00.50>été\n[01:02.00]<01:02.00>ici", lrc);
        Assert.Equal(["un été", "ici"], LyricsRules.ParseLrc(lrc, out bool tooLarge).Select(line => line.Text));
        Assert.False(tooLarge);
        string srt = Encoding.UTF8.GetString(LyricsFile.Write(clip, true));
        Assert.Equal("1\n00:00:59,999 --> 00:01:00,999\nun été\n\n2\n00:01:01,999 --> 00:01:02,999\nici", srt);
    }

    [Fact]
    public void SubtitlesKeepHoursAndGiveACollapsedWordOneMillisecond()
    {
        AudioClip clip = Source(new LyricWord("voice", 2.25, 2.25)) with { Start = 3600 };
        Assert.Equal("1\n01:00:00,250 --> 01:00:00,251\nvoice", Encoding.UTF8.GetString(LyricsFile.Write(clip, true)));
        Assert.Empty(LyricsFile.Write(clip with { Meta = null }, false));
    }

    [Fact]
    public async Task TheDownloadReadsTheOpenProjectOnlyForItsOwner()
    {
        await using RunningServer server = await RunningServer.StartAsync(Hosted());
        UserId owner = ProxyDoor.UserFor("hosted", "alice");
        ProjectId project = await CreateProjectAsync(server, user: "alice");
        MediaSummary media = await UploadAsync(server, TestWav.Build(SampleEncoding.Pcm16, 1, 48000, 48000, (_, _) => 0), "alice");
        string track = (await ApplyAsync(server, owner, project, "track_add", "\"kind\":\"audio\"")).Created.Single();
        string clip = (await ApplyAsync(server, owner, project, "clip_add",
            $"\"track\":\"{track}\",\"media\":\"{media.Id}\",\"duration\":1,\"start\":10")).Created.Single();
        string root = $"/api/projects/{project.Value}/clips/{clip}/lyrics/";
        using HttpRequestMessage empty = Request(HttpMethod.Get, root + "lrc", "alice");
        using HttpResponseMessage refused = await server.Client.SendAsync(empty);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);

        await ApplyAsync(server, owner, project, "lyrics_import_lrc", $"\"clip\":\"{clip}\",\"lrc\":\"[00:10.25]café\"");
        foreach (string format in new[] { "lrc", "srt" })
        {
            using HttpRequestMessage request = Request(HttpMethod.Get, root + format, "alice");
            using HttpResponseMessage response = await server.Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
            Assert.EndsWith("." + format, response.Content.Headers.ContentDisposition?.FileNameStar, StringComparison.Ordinal);
            string text = await response.Content.ReadAsStringAsync();
            Assert.Contains("café", text, StringComparison.Ordinal);
            Assert.Contains(format == "lrc" ? "[00:10.25]" : "00:00:10,250", text, StringComparison.Ordinal);

            using HttpRequestMessage other = Request(HttpMethod.Get, root + format, "bob");
            using HttpResponseMessage hidden = await server.Client.SendAsync(other);
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        }
    }
}
