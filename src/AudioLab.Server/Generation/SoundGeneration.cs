using AudioLab.Core.Model;
using AudioLab.Server.Doors;
using AudioLab.Server.Media;

namespace AudioLab.Server.Generation;

/// <summary>Text-conditioned sound generation using the locally installed Stable Audio Open Small model.</summary>
internal sealed partial class SoundGeneration(
    LocalGeneration jobs, SoundCatalog catalog, ISoundGenerator generator, ILogger<SoundGeneration> logger)
{
    internal static void Map(IEndpointRouteBuilder api)
    {
        RouteGroupBuilder routes = api.MapGroup("/generation/sound").AddEndpointFilter<MediaErrorFilter>();
        routes.MapGet(string.Empty, (SoundCatalog catalog) => Results.Json(catalog.List(), MediaJsonContext.Default.SoundInventory));
        routes.MapPost(string.Empty, (HttpContext http, GenerateSound request, SoundGeneration service, CancellationToken token) =>
            service.GenerateAsync(http.RequireUser(), request, token));
    }

    private Task<IResult> GenerateAsync(UserId user, GenerateSound request, CancellationToken token) =>
        jobs.RunAsync(user, SoundCatalog.Rate, "Stable Audio.wav", maxFrames => Generate(request, maxFrames, token), token);

    private (float[] Left, float[] Right) Generate(GenerateSound request, int maxFrames, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(request.Prompt) || request.Prompt.Length > GenerateSound.MaxPrompt)
        {
            throw new MediaRejectedException($"Describe a sound in up to {GenerateSound.MaxPrompt} characters.");
        }
        if (!double.IsFinite(request.Duration) || request.Duration < 1 || request.Duration > SoundCatalog.MaxSeconds)
        {
            throw new MediaRejectedException($"Choose a duration between 1 and {SoundCatalog.MaxSeconds} seconds.");
        }
        if (request.Steps is < 1 or > 100 || request.Seed is < 0)
        {
            throw new MediaRejectedException("Choose 1 to 100 steps and a nonnegative seed.");
        }
        int frames = (int)(request.Duration * SoundCatalog.Rate);
        if (frames > maxFrames)
        {
            throw new MediaQuotaExceededException("Choose a shorter duration or free space in Media.");
        }
        StableAudioFiles files = catalog.Resolve(request);
        try
        {
            (float[] left, float[] right) = generator.Generate(files, request, token);
            if (left.Length != frames || right.Length != frames)
            {
                throw new InvalidDataException("Unexpected sound length.");
            }
            return (left, right);
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
        {
            GenerationFailed(logger, exception.GetType().Name);
            throw new MediaRejectedException("Sound generation failed. Check the Stable Audio and T5 files.");
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Local sound generation failed ({Reason}).")]
    private static partial void GenerationFailed(ILogger logger, string reason);
}
