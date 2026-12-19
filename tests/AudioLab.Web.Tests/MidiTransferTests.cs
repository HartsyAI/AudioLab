using System.Net;
using System.Text.Json;
using AudioLab.Core.Api;
using AudioLab.Core.Model;
using AudioLab.Web.Services;

namespace AudioLab.Web.Tests;

/// <summary>MIDI transfers keep the application's path prefix, the raw file and the server's import result.</summary>
public sealed class MidiTransferTests
{
    private static readonly Uri _site = new("http://audiolab.test/lab/");

    /// <summary>Recorded MIDI keeps its timestamps and uses the application's base address.</summary>
    [Fact]
    public async Task RecordedMidiKeepsTheSitePrefix()
    {
        MidiTake take = new(1.25, 2, [new(60, 0.1, 0.7, 92)], [new(0.35, 64, 127)]);
        MidiTakeResult expected = new("clip", 12);
        byte[] answer = JsonSerializer.SerializeToUtf8Bytes(expected, ApiJsonContext.Default.MidiTakeResult);
        using RecordingHandler handler = RecordingHandler.Always(HttpStatusCode.Created, answer, "application/json");
        using HttpClient client = new(handler, false) { BaseAddress = _site };
        MidiTakeResult result = await new MidiTransfer(client).SaveAsync(ProjectId.From("song"), TrackId.From("keys"), take);
        Assert.Equal(expected, result);
        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal("/lab/api/projects/song/tracks/keys/midi/takes", sent.Path);
        Assert.Equal("application/json", sent.ContentType);
        Assert.Equal(JsonSerializer.SerializeToUtf8Bytes(take, ApiJsonContext.Default.MidiTake), sent.Body);
    }

    /// <summary>Names cannot inject query parameters and MIDI bytes are sent without text encoding.</summary>
    [Fact]
    public async Task ImportPreservesTheFileAndEscapesTheClipNameUnderTheSitePrefix()
    {
        MidiImportResult expected = new("clip", 42, 1, 0, 2, 96, 1, 0, 0);
        byte[] answer = JsonSerializer.SerializeToUtf8Bytes(expected, ApiJsonContext.Default.MidiImportResult);
        using RecordingHandler handler = RecordingHandler.Always(HttpStatusCode.Created, answer, "application/json");
        using HttpClient client = new(handler, false) { BaseAddress = _site };
        MidiTransfer transfer = new(client);
        byte[] bytes = [0x4d, 0x54, 0x68, 0x64, 0x00, 0x80, 0xff];
        using MemoryStream file = new(bytes);

        MidiImportResult result = await transfer.ImportAsync(ProjectId.From("song"), TrackId.From("keys"), "A&B + C", 1.25, file);

        Assert.Equal(expected, result);
        SentRequest sent = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal("/lab/api/projects/song/tracks/keys/midi?start=1.25&name=A%26B%20%2B%20C", sent.Path);
        Assert.Equal("audio/midi", sent.ContentType);
        Assert.Equal(bytes, sent.Body);
    }

    /// <summary>The piano roll receives the server's explanation when a MIDI file is refused.</summary>
    [Fact]
    public async Task AnInvalidFileShowsTheServersRefusal()
    {
        using StubHandler handler = new(HttpStatusCode.UnprocessableEntity, """{"title":"The file has no notes."}""", "application/problem+json");
        using HttpClient client = new(handler, false) { BaseAddress = _site };
        using MemoryStream file = new([0]);

        ApiException error = await Assert.ThrowsAsync<ApiException>(
            () => new MidiTransfer(client).ImportAsync(ProjectId.From("song"), TrackId.From("keys"), "Verse", 0, file));

        Assert.Equal("The file has no notes.", error.Message);
    }
}
