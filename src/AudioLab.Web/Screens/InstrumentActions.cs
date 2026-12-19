using AudioLab.Core.Model;
using AudioLab.Web.Services;

namespace AudioLab.Web.Screens;

/// <summary>Instrument edits available to the session and media panels.</summary>
public sealed class InstrumentActions
{
    /// <summary>Gives the track a synth preset or an empty sampler.</summary>
    public Func<TrackId, string, Task<EditResult>> Preset { get; init; } =
        (_, _) => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Sets the waveform of oscillator one or two.</summary>
    public Func<TrackId, int, OscillatorWave, Task<EditResult>> Wave { get; init; } =
        (_, _, _) => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Sets one numeric instrument parameter.</summary>
    public Func<TrackId, string, double, Task<EditResult>> Parameter { get; init; } =
        (_, _, _) => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Sets the MIDI note at which the sampler plays at its original pitch.</summary>
    public Func<TrackId, int, Task<EditResult>> Root { get; init; } =
        (_, _) => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Sets whether the sample continues after a note is released.</summary>
    public Func<TrackId, bool, Task<EditResult>> OneShot { get; init; } =
        (_, _) => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Assigns a library file or clears the sample.</summary>
    public Func<TrackId, MediaId?, string?, Task<EditResult>> Sample { get; init; } =
        (_, _, _) => Task.FromResult(EditResult.Refused("Not available."));

    /// <summary>Reports command refusals through the session page.</summary>
    public static InstrumentActions For(InstrumentEditor editor, Func<Task<EditResult>, Task<EditResult>> show)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(show);
        return new InstrumentActions
        {
            Preset = (track, preset) => show(editor.PresetAsync(track, preset)),
            Wave = (track, oscillator, wave) => show(editor.WaveAsync(track, oscillator, wave)),
            Parameter = (track, parameter, value) => show(editor.ParameterAsync(track, parameter, value)),
            Root = (track, note) => show(editor.RootAsync(track, note)),
            OneShot = (track, oneShot) => show(editor.OneShotAsync(track, oneShot)),
            Sample = (track, sample, sampleName) => show(editor.SampleAsync(track, sample, sampleName)),
        };
    }
}
