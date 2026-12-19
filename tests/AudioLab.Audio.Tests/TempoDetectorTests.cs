using AudioLab.Audio.Tests.Support;
using AudioLab.Audio.Wav;
using AudioLab.Core.Model;

namespace AudioLab.Audio.Tests;

public sealed class TempoDetectorTests
{
    [Theory]
    [InlineData(44100, 100)]
    [InlineData(48000, 120)]
    [InlineData(48000, 150)]
    [InlineData(22050, 75)]
    public async Task FindsThePulseOnlyInsideTheTrimmedIntervalEvenWithOppositeStereoPolarity(int rate, int bpm)
    {
        double Signal(int frame, int channel)
        {
            int local = frame - rate * 2;
            if (local < 0 || local >= rate * 6)
            {
                return frame % (rate / 3) < 200 ? 0.8 : 0;
            }
            return local % (rate * 60 / bpm) < rate / 40 ? channel == 0 ? 0.15 : -0.15 : 0;
        }
        using MemoryStream stream = new(TestWav.Build(SampleEncoding.Pcm16, 2, rate, rate * 10, Signal));
        double? estimate = await TempoDetector.EstimateAsync(stream, 2, 6, CancellationToken.None);
        Assert.Equal((double)bpm, estimate);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.3)]
    public async Task SilenceAndConstantLevelsGiveNoGuess(double value)
    {
        using MemoryStream stream = new(TestWav.Build(SampleEncoding.Pcm16, 1, 44100, 44100 * 3, (_, _) => value));
        Assert.Null(await TempoDetector.EstimateAsync(stream, 0, 3, CancellationToken.None));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(27.5)]
    [InlineData(40)]
    [InlineData(55)]
    [InlineData(83)]
    [InlineData(440)]
    public async Task ASteadyPitchDoesNotImplyABeat(double hz)
    {
        using MemoryStream stream = new(TestWav.Build(SampleEncoding.Pcm16, 1, 48000, 48000 * 5,
            (i, _) => 0.5 * Math.Sin(2 * Math.PI * hz * i / 48000)));
        Assert.Null(await TempoDetector.EstimateAsync(stream, 0, 5, CancellationToken.None));
    }

    [Fact]
    public async Task RepeatedBassAttacksRemainDetectable()
    {
        using MemoryStream stream = new(TestWav.Build(SampleEncoding.Pcm16, 1, 44100, 44100 * 5,
            (i, _) => i % 22050 < 4410 ? 0.5 * Math.Sin(2 * Math.PI * 40 * i / 44100) : 0));
        Assert.Equal(120, await TempoDetector.EstimateAsync(stream, 0, 5, CancellationToken.None));
    }

    [Fact]
    public async Task AShortExcerptDoesNotBorrowBeatsFromTheRestOfTheRecording()
    {
        using MemoryStream stream = new(TestWav.Build(SampleEncoding.Pcm16, 1, 48000, 48000 * 6, (i, _) => i % 24000 < 240 ? 0.5 : 0));
        Assert.Null(await TempoDetector.EstimateAsync(stream, 0, 1, CancellationToken.None));
        stream.Position = 0;
        Assert.Null(await TempoDetector.EstimateAsync(stream, 5, 12, CancellationToken.None));
    }
}
