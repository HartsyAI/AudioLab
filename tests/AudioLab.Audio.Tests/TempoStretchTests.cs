using AudioLab.Audio.Tests.Support;
using AudioLab.Audio.Wav;
using AudioLab.Core.Model;

namespace AudioLab.Audio.Tests;

public sealed class TempoStretchTests
{
    [Theory]
    [InlineData(8000, 0.25)]
    [InlineData(44100, 0.8)]
    [InlineData(48000, 1.25)]
    [InlineData(48000, 4.0)]
    public async Task ChangesDurationWithoutRepitchingOrSeparatingTheChannels(int sampleRate, double rate)
    {
        const int Hertz = 437;
        byte[] wav = TestWav.Build(SampleEncoding.Float32, 2, sampleRate, 4 * sampleRate,
            (i, ch) => (ch == 0 ? 0.6 : -0.6) * Math.Sin(2 * Math.PI * Hertz * i / sampleRate));
        using MemoryStream source = new(wav);
        using TempoStretchStream stretch = new(source, 0.5, 3, rate);
        using MemoryStream output = new();
        await stretch.CopyToAsync(output, 197);
        Assert.Equal(stretch.Length, output.Length);
        WavHeader info = WavReader.Read(output);
        Assert.Equal((long)Math.Round(3 * sampleRate / rate), info.Frames);
        Assert.Equal((2, sampleRate, SampleEncoding.Float32), (info.Channels, info.SampleRate, info.Encoding));
        float[] samples = Decode(output, info);
        int cycles = 0;
        double energy = 0;
        for (int i = 0; i < samples.Length; i += 2)
        {
            Assert.Equal(samples[i], -samples[i + 1]);
            energy += samples[i] * samples[i];
            if (i > 0 && samples[i] > 0 && samples[i - 2] <= 0)
            {
                cycles++;
            }
        }
        Assert.InRange(cycles / info.Duration, Hertz - 3, Hertz + 3);
        Assert.InRange(energy / info.Frames, 0.15, 0.19);
    }

    [Theory]
    [InlineData(SampleEncoding.Pcm16, 1, 0.25)]
    [InlineData(SampleEncoding.Pcm24, 8, 1.37)]
    [InlineData(SampleEncoding.Pcm32, 2, 4)]
    public void NeitherEdgeCanReadTheLoudAudioOutsideTheVisibleCut(SampleEncoding encoding, int channels, double rate)
    {
        byte[] wav = TestWav.Build(encoding, channels, 8000, 8000, (i, _) => i is >= 1000 and < 3000 ? 0 : 0.75);
        using MemoryStream source = new(wav);
        using TempoStretchStream stretch = new(source, 0.125, 0.25, rate);
        using MemoryStream output = new();
        stretch.CopyTo(output, 71);
        WavHeader info = WavReader.Read(output);
        Assert.Equal((long)Math.Round(2000 / rate), info.Frames);
        Assert.All(Decode(output, info), value => Assert.Equal(0, value));
        Assert.Equal(stretch.Length, stretch.Position);
    }

    [Fact]
    public async Task UnityRateRetainsEveryFrameEvenAtAnUnevenEnd()
    {
        byte[] wav = TestWav.Build(SampleEncoding.Float32, 1, 8000, 2017);
        using MemoryStream source = new(wav);
        using TempoStretchStream stretch = new(source, 0, 2017.0 / 8000, 1);
        using MemoryStream output = new();
        await stretch.CopyToAsync(output);
        Assert.Equal(Decode(source, WavReader.Read(source)), Decode(output, WavReader.Read(output)));
    }

    [Fact]
    public async Task CancellationAndUnsupportedRatesDoNotConsumeTheInput()
    {
        using MemoryStream source = new(TestWav.Build(SampleEncoding.Pcm16, 1, 8000, 8000));
        foreach (double rate in new[] { 0.24, 4.01, double.NaN, double.PositiveInfinity })
        {
            Assert.Throws<WavFormatException>(() => new TempoStretchStream(source, 0, 1, rate));
        }
        using TempoStretchStream stretch = new(source, 0, 1, 2);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stretch.ReadAsync(new byte[128], new CancellationToken(true)).AsTask());
        Assert.Equal(0, stretch.Position);
        Assert.True(source.CanRead);
    }

    private static float[] Decode(MemoryStream stream, WavHeader info)
    {
        float[] samples = new float[info.Frames * info.Channels];
        WavSamples.ToFloat(stream.ToArray().AsSpan((int)info.DataOffset, (int)info.DataBytes), info.Encoding, samples);
        return samples;
    }
}
