using AudioLab.Core.Commands;
using AudioLab.Core.Model;

namespace AudioLab.Web.Services;

/// <summary>One undoable change to the selected instrument per committed control.</summary>
/// <param name="live">The open project.</param>
public sealed class InstrumentEditor(LiveProject live)
{
    /// <summary>Gives the track a synth preset or an empty sampler.</summary>
    public Task<EditResult> PresetAsync(TrackId track, string preset)
    {
        return EditRunner.RunAsync(live, project =>
            live.SendAsync(new SetInstrumentPreset { Project = project, Track = track, Preset = preset }));
    }

    /// <summary>Sets the waveform of oscillator one or two.</summary>
    public Task<EditResult> WaveAsync(TrackId track, int oscillator, OscillatorWave wave)
    {
        return EditRunner.RunAsync(live, project =>
            live.SendAsync(new SetOscillatorWave { Project = project, Track = track, Oscillator = oscillator, Wave = wave }));
    }

    /// <summary>Sets one numeric instrument parameter.</summary>
    public Task<EditResult> ParameterAsync(TrackId track, string parameter, double value)
    {
        return EditRunner.RunAsync(live, project =>
            live.SendAsync(new SetInstrumentParameter { Project = project, Track = track, Parameter = parameter, Value = value }));
    }

    /// <summary>Sets the MIDI note at which the sampler plays at its original pitch.</summary>
    public Task<EditResult> RootAsync(TrackId track, int note)
    {
        return EditRunner.RunAsync(live, project =>
            live.SendAsync(new SetSamplerRootNote { Project = project, Track = track, Note = note }));
    }

    /// <summary>Sets whether the sample continues after a note is released.</summary>
    public Task<EditResult> OneShotAsync(TrackId track, bool oneShot)
    {
        return EditRunner.RunAsync(live, project =>
            live.SendAsync(new SetSamplerOneShot { Project = project, Track = track, OneShot = oneShot }));
    }

    /// <summary>Assigns a library file or clears the sample.</summary>
    public Task<EditResult> SampleAsync(TrackId track, MediaId? sample, string? sampleName)
    {
        return EditRunner.RunAsync(live, project =>
            live.SendAsync(new SetSamplerSample { Project = project, Track = track, Sample = sample, SampleName = sampleName }));
    }
}
