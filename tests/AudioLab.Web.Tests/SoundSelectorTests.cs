using System.Net;
using System.Net.Http.Json;
using AudioLab.Core.Model;
using AudioLab.Web.Screens;
using Microsoft.AspNetCore.Components.Web;

namespace AudioLab.Web.Tests;

/// <summary>Rendered selectors share the engine list but offer only suitable models for the current prompt.</summary>
public sealed class SoundSelectorTests
{
    /// <summary>Changing modes offers the installed engine while a missing optional engine explains how to set it up.</summary>
    [Fact]
    public async Task GenerateAndPaletteChooseMusicAndEffectsSeparately()
    {
        SoundInventory[] sounds =
        [
            new("stableaudio", "Stable Audio Open Small", 44100, 11.88, "Under Audio/music/FastVideo--stable-audio-open-small-Diffusers"),
            new("musicgen", "MusicGen Small", 32000, 30, null),
            new("audiogen", "AudioGen Medium", 16000, 30, null),
            new("acestep", "ACE-Step 1.5 Turbo", 48000, 30, null),
        ];
        using RecordingHandler handler = new(request => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = request.RequestUri!.AbsolutePath.EndsWith("/sound", StringComparison.Ordinal)
                ? JsonContent.Create(sounds, MediaJsonContext.Default.SoundInventoryArray)
                : JsonContent.Create(new SpeechInventory("kokoro", [], "No voices"), MediaJsonContext.Default.SpeechInventory),
        });
        using HttpClient http = new(handler, false) { BaseAddress = new Uri("http://example.test/") };
        Dictionary<string, object?> parameters = new() { ["Document"] = Song.Empty(), ["Actions"] = new SessionActions { CanEdit = true } };
        RenderedMarkup view = await RenderedMarkup.StartAsync<GeneratePanel>(parameters, services => SessionServices.Add(services, http));
        try
        {
            await view.RaiseOnAsync("Music", "onclick", new MouseEventArgs());
            Assert.Contains("MusicGen Small", view.Values("aria-label"));
            Assert.Contains("Instrumental description", view.Texts);
            await view.RaiseOnAsync("ACE-Step 1.5 Turbo", "onclick", new MouseEventArgs());
            Assert.Contains("Music style", view.Texts);
            Assert.Contains("English lyrics", view.Texts);
            await view.RaiseOnAsync("Stable Audio Open Small", "onclick", new MouseEventArgs());
            Assert.Contains(view.Texts, text => text.Contains("FastVideo--stable-audio", StringComparison.Ordinal));
            int priorTexts = view.Texts.Count;
            int priorLabels = view.Values("aria-label").Length;
            await view.RaiseOnAsync("Sound", "onclick", new MouseEventArgs());
            Assert.Contains("AudioGen Medium", view.Values("aria-label"));
            Assert.Contains("Sound description", view.Texts);
            Assert.DoesNotContain("English lyrics", view.Texts.Skip(priorTexts));
            Assert.DoesNotContain("ACE-Step 1.5 Turbo", view.Values("aria-label").Skip(priorLabels));
            await view.RaiseOnAsync("Sound palette", "onclick", new MouseEventArgs());
            await view.RaiseOnAsync("Loop with project tempo", "onclick", new MouseEventArgs());
            Assert.Contains("Seconds (1 to 30)", view.Texts);
        }
        finally
        {
            await view.DisposeServicesAsync();
        }
    }
}
