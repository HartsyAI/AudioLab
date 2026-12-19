using AudioLab.Audio;
using AudioLab.Core.Model;
using AudioLab.Server.Configuration;
using AudioLab.Server.Media;

namespace AudioLab.Server.Generation;

/// <summary>Admits a single local generation job and writes a verified stereo float WAV into the user's library.</summary>
internal sealed class LocalGeneration(AudioLabOptions options, MediaService media)
{
    private static readonly WavOptions _format = new() { Format = WavFormat.Float32 };
    private int _running;

    internal async Task<IResult> RunAsync(
        UserId user, int rate, string name, Func<int, (float[] Left, float[] Right)> generate, CancellationToken token)
    {
        if (options.Door.Kind != DoorKind.Desktop)
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Local generation requires the desktop app.");
        }
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
        {
            return Results.Problem(statusCode: StatusCodes.Status429TooManyRequests, title: "Another generation is running.");
        }
        try
        {
            MediaLimits limits = await media.LimitsAsync(user, token);
            int maxFrames = MaxFrames(limits, rate);
            (float[] left, float[] right) = await Task.Run(() => generate(maxFrames), token);
            token.ThrowIfCancellationRequested();
            if (left.Length == 0 || left.Length != right.Length || left.Length > maxFrames)
            {
                throw new MediaRejectedException("The generated audio was empty, incomplete or too long.");
            }
            using MemoryStream stream = new((int)WavStreamWriter.SizeOf(left.Length, _format));
            WavStreamWriter writer = new(stream, rate, left.Length, _format);
            await writer.WriteHeaderAsync(token);
            await writer.WriteAsync(left, right, token);
            await writer.CompleteAsync(token);
            if (writer.NonFiniteSamples != 0)
            {
                throw new MediaRejectedException("The model returned invalid audio.");
            }
            stream.Position = 0;
            MediaRecord saved = await media.UploadAsync(user, name, stream, stream.Length, token);
            return Results.Json(MediaSummary.Of(saved), MediaJsonContext.Default.MediaSummary, statusCode: StatusCodes.Status201Created);
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }

    private int MaxFrames(MediaLimits limits, int rate)
    {
        long bytes = Math.Min(Math.Min(limits.BytesRemaining, limits.MaxUploadBytes), Math.Min(options.Render.MaxBytes, Array.MaxLength));
        long frames = (bytes - WavStreamWriter.SizeOf(1, _format)) / (sizeof(float) * 2) + 1;
        if (limits.FilesRemaining == 0 || bytes < WavStreamWriter.SizeOf(1, _format))
        {
            throw new MediaQuotaExceededException("There is no space in Media for generated audio.");
        }
        frames = Math.Min(frames, options.Render.MaxDecodedBytesPerFile / (2 * sizeof(float)));
        return (int)Math.Min(frames, options.Render.MaxSeconds * rate);
    }
}
