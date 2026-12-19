using AudioLab.Audio;
using AudioLab.Audio.Wav;
using AudioLab.Core.Model;
using AudioLab.Server.Configuration;
using AudioLab.Server.Media;
using AudioLab.Server.Render;

namespace AudioLab.Server.Generation;

/// <summary>Reads the selected part of an owned file, before clip effects, keeping only complete source frames.</summary>
internal static class ReferenceAudio
{
    private const int Rate = 24000;

    internal static float[] Read(MediaService media, UserId user, SpeechReference reference, AudioLabOptions options, CancellationToken token)
    {
        if (reference.Length is < 1 or > SpeechReference.MaxSeconds || reference.Length > options.Render.MaxSeconds)
        {
            throw new MediaRejectedException("Use a voice reference between one and ten seconds long.");
        }
        using FileStream stream = media.OpenContent(user, reference.Media);
        try
        {
            WavHeader interval = WavExcerpt.Interval(stream, reference.Offset, reference.Length);
            int channels = Math.Min(interval.Channels, 2);
            long bytes = interval.Frames * channels * sizeof(float);
            long monoBytes = (long)Resampler.OutputFrames(interval.Frames, interval.SampleRate, Rate) * sizeof(float);
            long converted = interval.SampleRate == Rate ? 0 : channels * monoBytes;
            if (Math.Max(bytes, converted) > options.Render.MaxDecodedBytesPerFile
                || bytes + converted + monoBytes > options.Render.MaxDecodedBytesPerRender)
            {
                throw new MediaRejectedException("The reference exceeds the audio decode limit.");
            }
            PcmAudio source = UserMediaSource.Decode(stream, interval, channels, token);
            PcmAudio audio = Resampler.ToRate(source, Rate, token);
            float[] mono = audio.Channel(0).ToArray();
            if (channels == 2)
            {
                ReadOnlySpan<float> right = audio.Channel(1);
                for (int i = 0; i < mono.Length; i++)
                {
                    mono[i] = mono[i] * 0.5f + right[i] * 0.5f;
                }
            }
            if (!mono.Any(sample => Math.Abs(sample) > 0.000001f))
            {
                throw new MediaRejectedException("Choose a reference with audible speech.");
            }
            return mono;
        }
        catch (WavFormatException exception)
        {
            throw new MediaRejectedException(exception.Message);
        }
    }
}
