using AudioLab.Audio;
using AudioLab.Core.Model;
using AudioLab.Server.Configuration;
using AudioLab.Server.Doors;
using AudioLab.Server.Media;
using HartsyInference.Audio.Models.Kokoro;

namespace AudioLab.Server.Generation;

/// <summary>Generates a local speech clip on CPU and writes it to the current user's media library.</summary>
internal sealed partial class SpeechGeneration(
    AudioLabOptions options, SpeechCatalog catalog, ISpeechSynthesizer synthesizer, MediaService media, ILogger<SpeechGeneration> logger)
{
    private static readonly WavOptions _format = new() { Format = WavFormat.Float32 };
    private static readonly int _sampleRate = KokoroConfig.V1.SampleRate;
    private int _running;

    internal static void Map(IEndpointRouteBuilder api)
    {
        RouteGroupBuilder routes = api.MapGroup("/generation/speech").AddEndpointFilter<MediaErrorFilter>();
        routes.MapGet(string.Empty, (SpeechCatalog catalog) => Results.Json(catalog.List(), MediaJsonContext.Default.SpeechInventory));
        routes.MapPost(string.Empty, (HttpContext http, GenerateSpeech request, SpeechGeneration service, CancellationToken token) =>
            service.GenerateAsync(http.RequireUser(), request, token));
    }

    private async Task<IResult> GenerateAsync(UserId user, GenerateSpeech request, CancellationToken token)
    {
        if (options.Door.Kind != DoorKind.Desktop)
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Local speech generation requires the desktop app.");
        }
        Validate(request);
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
        {
            return Results.Problem(statusCode: StatusCodes.Status429TooManyRequests, title: "Another speech generation is running.");
        }
        try
        {
            KokoroFiles files = catalog.Resolve(request);
            MediaLimits limits = await media.LimitsAsync(user, token);
            int maxFrames = MaxFrames(limits);
            float[] audio = await Task.Run(() => Synthesize(files, request, maxFrames, token), token);
            token.ThrowIfCancellationRequested();
            if (audio.Length == 0 || audio.Length > maxFrames)
            {
                throw new MediaRejectedException("No speech fits the available space. Try a shorter passage.");
            }
            using MemoryStream stream = new((int)WavStreamWriter.SizeOf(audio.Length, _format));
            WavStreamWriter writer = new(stream, _sampleRate, audio.Length, _format);
            await writer.WriteHeaderAsync(token);
            await writer.WriteAsync(audio, audio, token);
            await writer.CompleteAsync(token);
            if (writer.NonFiniteSamples != 0)
            {
                throw new MediaRejectedException("The model returned invalid audio.");
            }
            stream.Position = 0;
            MediaRecord saved = await media.UploadAsync(user, $"Speech {request.Voice}.wav", stream, stream.Length, token);
            return Results.Json(MediaSummary.Of(saved), MediaJsonContext.Default.MediaSummary, statusCode: StatusCodes.Status201Created);
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }

    private static void Validate(GenerateSpeech request)
    {
        if (string.IsNullOrWhiteSpace(request.Text) || request.Text.Length > GenerateSpeech.MaxText)
        {
            throw new MediaRejectedException($"Enter a passage of up to {GenerateSpeech.MaxText} characters.");
        }
        if (request.Speed is { } speed && (!double.IsFinite(speed) || speed is < 0.25 or > 4))
        {
            throw new MediaRejectedException("Choose a speed between 0.25 and 4.");
        }
        if (request.BlendWeight is { } weight && (request.BlendVoice is null || !double.IsFinite(weight) || weight is < 0 or > 1))
        {
            throw new MediaRejectedException("Choose a second voice and a blend weight between 0 and 1.");
        }
    }

    private int MaxFrames(MediaLimits limits)
    {
        long bytes = Math.Min(Math.Min(limits.BytesRemaining, limits.MaxUploadBytes), Math.Min(options.Render.MaxBytes, Array.MaxLength));
        long frames = (bytes - WavStreamWriter.SizeOf(1, _format)) / (sizeof(float) * 2) + 1;
        if (limits.FilesRemaining == 0 || bytes < WavStreamWriter.SizeOf(1, _format))
        {
            throw new MediaQuotaExceededException("There is no space in Media for speech.");
        }
        frames = Math.Min(frames, options.Render.MaxDecodedBytesPerFile / (2 * sizeof(float)));
        return (int)Math.Min(frames, options.Render.MaxSeconds * _sampleRate);
    }

    private float[] Synthesize(KokoroFiles files, GenerateSpeech request, int maxFrames, CancellationToken token)
    {
        try
        {
            return synthesizer.Synthesize(files, request, maxFrames, token);
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
        {
            SynthesisFailed(logger, exception.GetType().Name);
            throw new MediaRejectedException("Speech synthesis failed. Check the voice and model files or try a shorter passage.");
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Local speech synthesis failed ({Reason}).")]
    private static partial void SynthesisFailed(ILogger logger, string reason);
}
