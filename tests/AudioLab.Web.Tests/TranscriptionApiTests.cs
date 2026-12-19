using System.Net;
using System.Text;
using AudioLab.Core.Transcription;
using AudioLab.Web.Services;

namespace AudioLab.Web.Tests;

/// <summary>Checks route selection, identity and checkpoint semantics without starting a model.</summary>
public sealed class TranscriptionApiTests
{
    private const string Hash = "0000000000000000000000000000000000000000000000000000000000000000";
    private const string Document = """
        {"version":1,"media":"m1","sha256":"0000000000000000000000000000000000000000000000000000000000000000",
        "model":"speech","duration":3,"segments":[{"start":0,"end":3,"text":"hello","kind":"speech"}]}
        """;
    private const string Running = """
        {"media":"m1","state":"running","chunksDone":1,"chunks":3,"reachedSeconds":28,
        "cancelRequested":true,"reason":null,"strippedCharacters":0}
        """;

    private static TranscriptionApi Api(RecordingHandler handler)
        => new(new HttpClient(handler, false) { BaseAddress = new Uri("http://audiolab.test/prefix/") });

    private static RecordingHandler Reply(HttpStatusCode status, string body)
        => RecordingHandler.Always(status, Encoding.UTF8.GetBytes(body), "application/json");

    /// <summary>Opening a file only reads status. Only an explicit command can start, resume or stop a job.</summary>
    [Fact]
    public async Task CommandsAddressOnlyTheChosenFile()
    {
        RecordingHandler handler = Reply(HttpStatusCode.OK, Running);
        TranscriptionApi api = Api(handler);
        await api.StatusAsync("m1", CancellationToken.None);
        await api.StartAsync("m1", CancellationToken.None);
        await api.ResumeAsync("m1", CancellationToken.None);
        TranscriptionStatus stopping = await api.CancelAsync("m1", CancellationToken.None);
        Assert.True(stopping.CancelRequested);
        Assert.Equal(TranscriptionState.Running, stopping.State);
        Assert.Equal(1, stopping.ChunksDone);
        const string Path = "/prefix/api/media/m1/transcription";
        Assert.Collection(handler.Requests,
            sent => Assert.Equal((HttpMethod.Get, Path), (sent.Method, sent.Path)),
            sent => Assert.Equal((HttpMethod.Post, Path), (sent.Method, sent.Path)),
            sent => Assert.Equal((HttpMethod.Post, Path + "/resume"), (sent.Method, sent.Path)),
            sent => Assert.Equal((HttpMethod.Post, Path + "/cancel"), (sent.Method, sent.Path)));
    }

    /// <summary>A missing job is normal until a user acts. A missing transcript or media must still report the error.</summary>
    [Fact]
    public async Task OnlyMissingStatusIsEmpty()
    {
        TranscriptionApi api = Api(Reply(HttpStatusCode.NotFound, "{}"));
        Assert.Null(await api.StatusAsync("m1", CancellationToken.None));
        await Assert.ThrowsAsync<ApiException>(() => api.StartAsync("m1", CancellationToken.None));
        await Assert.ThrowsAsync<ApiException>(() => api.TranscriptAsync("m1", Hash, CancellationToken.None));
    }

    /// <summary>Refuse another file's job and a refusal from the server, even when refreshing an idle file.</summary>
    [Fact]
    public async Task StatusRequiresTheChosenMediaAndASuccessfulResponse()
    {
        await Assert.ThrowsAsync<ApiException>(() => Api(Reply(HttpStatusCode.OK, Running)).StatusAsync("m2", CancellationToken.None));
        await Assert.ThrowsAsync<ApiException>(() => Api(Reply(HttpStatusCode.Forbidden, "{}")).StatusAsync("m1", CancellationToken.None));
    }

    /// <summary>Read only matching media and retain speech without inventing word timings.</summary>
    [Fact]
    public async Task TranscriptPreservesTheSegmentAndChecksIdentity()
    {
        RecordingHandler handler = Reply(HttpStatusCode.OK, Document);
        TranscriptionApi api = Api(handler);
        TranscriptDocument transcript = await api.TranscriptAsync("m1", Hash, CancellationToken.None);
        Assert.Equal("/prefix/api/media/m1/transcript", Assert.Single(handler.Requests).Path);
        TranscriptSegment segment = Assert.Single(transcript.Segments);
        Assert.Equal("hello", segment.Text);
        Assert.Null(segment.Words);
        await Assert.ThrowsAsync<ApiException>(() => api.TranscriptAsync("m1", new string('1', 64), CancellationToken.None));
        await Assert.ThrowsAsync<ApiException>(() => api.TranscriptAsync("m2", Hash, CancellationToken.None));
    }
}
