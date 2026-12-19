using AudioLab.Core.Model;
using AudioLab.Server.Doors;
using AudioLab.Server.Media;
using HartsyInference.Audio.Models.Kokoro;

namespace AudioLab.Server.Generation;

/// <summary>Generates a local speech clip on CPU and writes it to the current user's media library.</summary>
internal sealed partial class SpeechGeneration(
    LocalGeneration jobs, SpeechCatalog catalog, ISpeechSynthesizer synthesizer, ILogger<SpeechGeneration> logger)
{
    private static readonly int _sampleRate = KokoroConfig.V1.SampleRate;

    internal static void Map(IEndpointRouteBuilder api)
    {
        RouteGroupBuilder routes = api.MapGroup("/generation/speech").AddEndpointFilter<MediaErrorFilter>();
        routes.MapGet(string.Empty, (SpeechCatalog catalog) => Results.Json(catalog.List(), MediaJsonContext.Default.SpeechInventory));
        routes.MapPost(string.Empty, (HttpContext http, GenerateSpeech request, SpeechGeneration service, CancellationToken token) =>
            service.GenerateAsync(http.RequireUser(), request, token));
    }

    private Task<IResult> GenerateAsync(UserId user, GenerateSpeech request, CancellationToken token) =>
        jobs.RunAsync(user, _sampleRate, $"Speech {request.Voice}.wav", maxFrames =>
        {
            Validate(request);
            KokoroFiles files = catalog.Resolve(request);
            float[] mono = Synthesize(files, request, maxFrames, token);
            return (mono, mono);
        }, token);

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
