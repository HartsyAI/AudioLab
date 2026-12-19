using AudioLab.Core.Model;
using AudioLab.Web.Screens;

namespace AudioLab.Web.Tests;

/// <summary>Palette actions work from the saved result rather than the current form.</summary>
public sealed class PaletteSoundTests
{
    /// <summary>A variation preserves model, tempo prompt and options, follows the decoded duration and always changes seed.</summary>
    [Fact]
    public void VariationUsesTheActualDuration()
    {
        GenerateSound request = new("stableaudio", "Synth bass, 117 BPM", 4, 7, 42);
        PaletteSound sound = new(request, Song.Media("m1", "Bass.wav", 3.25));
        GenerateSound variation = sound.Variation();
        Assert.NotNull(variation.Seed);
        Assert.NotEqual(request.Seed, variation.Seed);
        Assert.Equal(request with { Seed = variation.Seed, Duration = 3.25 }, variation);
    }

    /// <summary>Converting seconds back to frames must not shorten a sound by one frame on every variation.</summary>
    [Fact]
    public void VariationKeepsTheLastFrame()
    {
        const int Frames = 44109;
        MediaSummary file = Song.Media("m1", "Bass.wav", Frames / 44100.0) with { SampleRate = 44100 };
        PaletteSound sound = new(new GenerateSound("stableaudio", "Bass", 1.1), file);
        Assert.Equal(Frames, (int)(sound.Variation().Duration * file.SampleRate));
    }

    /// <summary>The one-shot preview references exactly the stored sample without a project edit.</summary>
    [Fact]
    public void PreviewUsesTheStoredFile()
    {
        PaletteSound sound = new(new GenerateSound("stableaudio", "Rain", 1), Song.Media("m1", "Rain.wav", 1));
        BeatLane preview = sound.Preview;
        Assert.Equal(MediaId.From("m1"), preview.Media);
        Assert.True(Assert.Single(preview.Steps));
        Assert.Equal(1, preview.Gain);
    }
}
