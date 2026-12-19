using AudioLab.Core.Model;
using AudioLab.Server.Doors;
using AudioLab.Server.Media;

namespace AudioLab.Server.Generation;

/// <summary>Text-conditioned sound generation using locally installed models.</summary>
internal sealed partial class SoundGeneration(
    LocalGeneration jobs, SoundCatalog catalog, ISoundGenerator<StableAudioFiles> stable,
    ISoundGenerator<AudioCraftFiles> craft, ISoundGenerator<AceStepFiles> ace, ILogger<SoundGeneration> logger)
{
    internal static void Map(IEndpointRouteBuilder api)
    {
        RouteGroupBuilder routes = api.MapGroup("/generation/sound").AddEndpointFilter<MediaErrorFilter>();
        routes.MapGet(string.Empty, (SoundCatalog catalog) => Results.Json(catalog.List(), MediaJsonContext.Default.SoundInventoryArray));
        routes.MapPost(string.Empty, (HttpContext http, GenerateSound request, SoundGeneration service, CancellationToken token) =>
            service.GenerateAsync(http.RequireUser(), request, token));
    }

    private Task<IResult> GenerateAsync(UserId user, GenerateSound request, CancellationToken token)
    {
        SoundInventory model = catalog.Describe(request.Model);
        return jobs.RunAsync(user, model.Rate, model.Name + ".wav", maxFrames => Generate(model, request, maxFrames, token), token);
    }

    private (float[] Left, float[] Right) Generate(SoundInventory model, GenerateSound request, int maxFrames, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(request.Prompt) || request.Prompt.Length > GenerateSound.MaxPrompt)
        {
            throw new MediaRejectedException($"Describe a sound in up to {GenerateSound.MaxPrompt} characters.");
        }
        if (!double.IsFinite(request.Duration) || request.Duration < 1 || request.Duration > model.MaxSeconds)
        {
            throw new MediaRejectedException($"Choose a duration between 1 and {model.MaxSeconds} seconds.");
        }
        if (model.Model != "acestep" && (request.Lyrics is not null || request.Bpm is not null || request.BeatsPerBar is not null))
        {
            throw new MediaRejectedException("Only ACE-Step accepts lyrics and tempo fields.");
        }
        if (request.Lyrics?.Length > GenerateSound.MaxPrompt || request.Bpm is < (int)ProjectLimits.MinBpm or > (int)ProjectLimits.MaxBpm
            || request.BeatsPerBar is not (null or 2 or 3 or 4 or 6))
        {
            throw new MediaRejectedException("Check the lyric length, tempo and beats per bar.");
        }
        int limit = GenerateSound.StepLimit(model.Model);
        if (limit == 0 && request.Steps is not null)
        {
            throw new MediaRejectedException($"{model.Name} does not accept diffusion steps.");
        }
        if (request.Steps is < 1 || request.Steps > limit)
        {
            throw new MediaRejectedException($"Choose 1 to {limit} steps.");
        }
        if (request.Seed is < 0)
        {
            throw new MediaRejectedException("Choose a nonnegative seed.");
        }
        int frames = (int)(request.Duration * model.Rate);
        if (frames > maxFrames)
        {
            throw new MediaQuotaExceededException("Choose a shorter duration or free space in Media.");
        }
        if (model.Setup is not null)
        {
            throw new MediaRejectedException(model.Setup);
        }
        try
        {
            (float[] left, float[] right) = model.Model switch
            {
                "stableaudio" => stable.Generate(catalog.StableFiles(), request, token),
                "acestep" => ace.Generate(catalog.AceFiles(), request, token),
                _ => craft.Generate(catalog.CraftFiles(model.Model), request, token),
            };
            if (left.Length != frames || right.Length != frames)
            {
                throw new InvalidDataException("Unexpected sound length.");
            }
            return (left, right);
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
        {
            GenerationFailed(logger, exception.GetType().Name);
            throw new MediaRejectedException($"Sound generation failed. Check the {model.Name} files.");
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Local sound generation failed ({Reason}).")]
    private static partial void GenerationFailed(ILogger logger, string reason);
}
