using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AudioLab.Core.Model;
using AudioLab.Web.Screens;
using AudioLab.Web.Services;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace AudioLab.Web.Tests;

/// <summary>Speech generation with explicit reference selection can work without any installed voice packs.</summary>
public sealed class ReferenceSpeechTests
{
    /// <summary>The selection follows edits until Generate, then the request captures just the visible source interval.</summary>
    [Fact]
    public async Task ReferenceSpeechFollowsTheSelectionAndRequiresAClip()
    {
        AudioClip clip = Song.Audio("verse", 12, 8) with { Offset = 2, TrimEnd = 1 };
        Track track = Song.NewTrack("voice", 64, clip);
        SessionSelection selection = new();
        MediaSummary file = Song.Media("line", "Speech.wav");
        using RecordingHandler handler = new(request => request.Method == HttpMethod.Get
            ? new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new SpeechInventory("kokoro", [], "No voices"), MediaJsonContext.Default.SpeechInventory),
            }
            : new HttpResponseMessage(HttpStatusCode.Created) { Content = JsonContent.Create(file, MediaJsonContext.Default.MediaSummary) });
        using HttpClient http = new(handler, false) { BaseAddress = new Uri("http://example.test/") };
        List<MediaSummary> placed = [];
        SessionActions actions = new()
        {
            CanEdit = true,
            PlaceGenerated = (generated, _, _) =>
            {
                placed.Add(generated);
                return Task.CompletedTask;
            },
        };
        Dictionary<string, object?> parameters = new() { ["Document"] = Song.Empty() with { Tracks = [track] }, ["Actions"] = actions };
        RenderedMarkup view = await RenderedMarkup.StartAsync<GeneratePanel>(parameters, services =>
        {
            services.AddSingleton(selection);
            services.AddScoped(_ => new MediaApi(http, http));
            SessionServices.Add(services, http);
        });
        try
        {
            await view.RaiseOnAsync("Use selected clip as voice reference", "onclick", new MouseEventArgs());
            Assert.Contains("Select an audio clip with speech.", view.Texts);
            await view.RaiseAsync("oninput", new ChangeEventArgs { Value = "An original line." });
            await view.RaiseOnAsync("Generate speech", "onclick", new MouseEventArgs());
            Assert.Empty(placed);
            await view.RunAsync(() => selection.SelectClip(track.Id, clip.Id));
            Assert.Contains(view.Texts, value => value.Contains("verse · first 5 s", StringComparison.Ordinal));
            await view.RaiseOnAsync("Generate speech", "onclick", new MouseEventArgs());
            Assert.Equal(file.Id, Assert.Single(placed).Id);
            SentRequest sent = Assert.Single(handler.Requests, item => item.Method == HttpMethod.Post);
            GenerateSpeech? speech = JsonSerializer.Deserialize(sent.Body, MediaJsonContext.Default.GenerateSpeech);
            Assert.Equal(new GenerateSpeech("chatterbox", "An original line.", "clip", Reference: new SpeechReference(clip.Media, 2, 5)), speech);
        }
        finally
        {
            await view.DisposeServicesAsync();
        }
    }
}
