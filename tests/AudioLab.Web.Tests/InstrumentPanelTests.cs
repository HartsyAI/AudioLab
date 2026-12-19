using AudioLab.Core.Commands;
using AudioLab.Core.Model;
using AudioLab.Core.Rules;
using AudioLab.Web.Screens;
using AudioLab.Web.Services;
using AudioLab.Web.Session;

namespace AudioLab.Web.Tests;

/// <summary>Tests the instrument controls through their Core rules and the actual command sender.</summary>
public sealed class InstrumentPanelTests
{
    /// <summary>Every preset maps back to itself and reaches both limits, including short attacks and high cutoff frequencies.</summary>
    [Fact]
    public void AllKnobsReachBothLimitsAndRoundTripPresets()
    {
        IEnumerable<Instrument> sounds = InstrumentPresets.SynthNames.Select(InstrumentPresets.CreateSynth).Cast<Instrument>()
            .Append(InstrumentPresets.CreateSampler());
        foreach (Instrument sound in sounds)
        {
            foreach (InstrumentParameter parameter in InstrumentRules.Parameters(sound))
            {
                InstrumentDial dial = new(parameter);
                Assert.Equal(parameter.Min, dial.Value(-1));
                Assert.Equal(parameter.Max, dial.Value(1));
                double position = dial.Position(sound);
                Assert.Equal(parameter.Get(sound), dial.Value(position), 9);
                Assert.NotEmpty(dial.Display(position));
            }
        }
        for (int pitch = InstrumentRules.LowestNote; pitch <= InstrumentRules.HighestNote; pitch++)
        {
            Assert.Equal(pitch, InstrumentsPanel.Root(2.0 * pitch / InstrumentRules.HighestNote - 1));
        }
    }

    /// <summary>One command goes out per committed control, and clearing the sample sends neither a file nor a name.</summary>
    [Fact]
    public async Task EveryControlAddressesTheSelectedTrackAndReportsRefusals()
    {
        Track track = Song.WithMidi("t1");
        FakeProjectHub hub = new()
        {
            JoinDocument = ProjectJson.Write(Song.Empty().With(track)),
            Reply = FakeProjectHub.Refused(CommandErrorCode.NotFound, "The track was removed."),
        };
        await using LiveProject live = new(new FakeHubFactory(hub), new CommandSender(CoreCommands.CreateRegistry()));
        await live.OpenAsync("song");
        int reports = 0;
        InstrumentActions actions = InstrumentActions.For(new InstrumentEditor(live), task =>
        {
            reports++;
            return task;
        });
        MediaId file = MediaId.From("med_bell");
        EditResult result = await actions.Wave(track.Id, 2, OscillatorWave.Sine);
        Assert.Equal("The track was removed.", result.Refusal);
        await actions.Parameter(track.Id, "cutoff", 950);
        await actions.Preset(track.Id, InstrumentPresets.Sampler);
        await actions.Root(track.Id, 64);
        await actions.OneShot(track.Id, true);
        await actions.Sample(track.Id, file, "Bell");
        await actions.Sample(track.Id, null, null);
        Assert.Equal(7, reports);
        Command[] sent = [.. hub.Sent.Select(item => CoreCommands.CreateRegistry().Parse(item.Command, item.Json).Command!)];
        Assert.Collection(
            sent,
            c => Assert.True(c is SetOscillatorWave { Oscillator: 2, Wave: OscillatorWave.Sine } wave && wave.Track == track.Id),
            c => Assert.True(c is SetInstrumentParameter { Parameter: "cutoff", Value: 950 } setting && setting.Track == track.Id),
            c => Assert.True(c is SetInstrumentPreset { Preset: InstrumentPresets.Sampler } preset && preset.Track == track.Id),
            c => Assert.True(c is SetSamplerRootNote { Note: 64 } root && root.Track == track.Id),
            c => Assert.True(c is SetSamplerOneShot { OneShot: true } hit && hit.Track == track.Id),
            c => Assert.True(c is SetSamplerSample { SampleName: "Bell" } set && set.Sample == file && set.Track == track.Id),
            c => Assert.True(c is SetSamplerSample { SampleName: null, Sample: null } clear && clear.Track == track.Id));
    }
}
