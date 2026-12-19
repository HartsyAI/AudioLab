using AudioLab.Core.Model;
using AudioLab.Web.Components;

namespace AudioLab.Web.Screens;

/// <summary>Separate music and effect preferences. A missing selected model stays visible with its setup guidance.</summary>
internal sealed class SoundChoices
{
    private string? _music;
    private string? _effects;

    internal IReadOnlyList<SoundInventory> Models { get; set; } = [];

    internal SoundInventory? Selected(bool music)
    {
        string? id = music ? _music : _effects;
        IEnumerable<SoundInventory> choices = Available(music);
        return choices.FirstOrDefault(item => item.Model == id) ?? choices.FirstOrDefault(item => item.Setup is null) ?? choices.FirstOrDefault();
    }

    internal void Choose(bool music, string id)
    {
        if (music)
        {
            _music = id;
        }
        else
        {
            _effects = id;
        }
    }

    internal IReadOnlyList<SegmentItem> Items(bool music, string? reason) =>
        [.. Available(music).Select(item => new SegmentItem(item.Model, item.Name,
            Label: item.Model == "stableaudio" ? "Stable Audio" : item.Name.Split(' ')[0], Reason: reason))];

    private IEnumerable<SoundInventory> Available(bool music) =>
        Models.Where(item => item.Model == "stableaudio" || (music ? item.Model is "musicgen" or "acestep" : item.Model == "audiogen"));
}
