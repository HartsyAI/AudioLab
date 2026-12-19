using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Web.Session;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>Switches between installed voice packs and speech based on the visible part of a selected audio clip.</summary>
public sealed partial class GeneratePanel
{
    private bool _useClip;
    private SpeechInventory? _speech;

    [Inject]
    private SessionSelection Selection { get; set; } = default!;

    private bool SpeechReady => _useClip ? _speech is { ReferenceSetup: null } : _voices.Count > 0;

    private string? Setup => Speech && _useClip ? _speech?.ReferenceSetup : _setup;

    private AudioClip? Source => Selection.Clip is { } id ? LyricsTiming.Find(Document, id)?.Clip : null;

    private string? ReferenceProblem => Source is not { } clip ? "Select an audio clip with speech."
        : ClipRules.VisibleLength(clip) < 1 ? "Select at least one second of speech." : null;

    private string ReferenceLabel => ReferenceProblem ?? $"Chatterbox · {Source!.Name} · first {Excerpt(Source).Length:0.###} s of visible audio";

    private static SpeechReference Excerpt(AudioClip clip) =>
        new(clip.Media, clip.Offset, Math.Min(ClipRules.VisibleLength(clip), SpeechReference.MaxSeconds));

    private void ToggleReference() => _useClip = !_useClip;

    private void OnSelection()
    {
        if (Speech && _useClip)
        {
            _ = InvokeAsync(StateHasChanged);
        }
    }

    private GenerateSpeech SpeechRequest() => _useClip ? new GenerateSpeech("chatterbox", _text, "clip", Reference: Excerpt(Source!))
        : _options.Request(_model, _text);
}
