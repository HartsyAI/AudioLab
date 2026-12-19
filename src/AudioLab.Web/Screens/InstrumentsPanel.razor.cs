using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Web.Components;
using Microsoft.AspNetCore.Components;

namespace AudioLab.Web.Screens;

/// <summary>The selected instrument's presets, oscillators, sampler and numeric settings.</summary>
public sealed partial class InstrumentsPanel
{
    private static readonly IReadOnlyList<MenuItem> _presets = [.. InstrumentPresets.Names.Select(name => new MenuItem(name, name, string.Empty))];
    private static readonly IReadOnlyList<MenuItem> _waves =
        [.. Enum.GetNames<OscillatorWave>().Select(name => new MenuItem(name, name, string.Empty))];

    private bool _bouncing;

    /// <summary>The current project.</summary>
    [Parameter, EditorRequired]
    public ProjectDocument Document { get; set; } = null!;

    /// <summary>The arrangement selection.</summary>
    [Parameter]
    public TrackId? Selected { get; set; }

    /// <summary>The available session edits.</summary>
    [Parameter, EditorRequired]
    public SessionActions Actions { get; set; } = null!;

    private Track? Current => Document.Tracks.FirstOrDefault(track => track.Id == Selected && track.Kind == TrackKind.Instrument);

    private static string Title(Instrument sound) => sound is SynthInstrument synth ? synth.Preset : InstrumentPresets.Sampler;

    private static Instrument Defaults(Instrument sound) => sound is SynthInstrument synth
        ? InstrumentPresets.CreateSynth(synth.Preset)
        : InstrumentPresets.CreateSampler();

    private static string SampleName(SamplerInstrument sound) => sound.Sample is null
        ? "Silent until you select a file in Media and choose Use as sample."
        : string.IsNullOrEmpty(sound.SampleName) ? sound.Sample.Value.Value : sound.SampleName;

    private static double RootPosition(int pitch) => 2.0 * pitch / InstrumentRules.HighestNote - 1;

    internal static int Root(double position) => (int)Math.Round((Math.Clamp(position, -1, 1) + 1) * InstrumentRules.HighestNote / 2);

    private static string RootName(double position) => NoteRules.Name(Root(position));

    private string? BounceReason(Track track) => !Actions.CanEdit ? Actions.Reason
        : _bouncing ? "Rendering the instrument." : InstrumentRules.BounceBlock(track, Document.Groups);

    private async Task BounceAsync(Track track)
    {
        if (!Actions.CanEdit || BounceReason(track) is not null)
        {
            return;
        }
        _bouncing = true;
        try
        {
            await Actions.Bounce(track.Id);
        }
        finally
        {
            _bouncing = false;
        }
    }

    private Task PresetAsync(TrackId track, MenuItem item) => Actions.Instruments.Preset(track, item.Id);

    private Task WaveAsync(TrackId track, int oscillator, MenuItem item) =>
        Actions.Instruments.Wave(track, oscillator, Enum.Parse<OscillatorWave>(item.Id));
}
