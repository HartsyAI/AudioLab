using System.Text.Json;
using AudioLab.Core.Model;
using AudioLab.Core.Transcription;
using AudioLab.Server.Doors;
using AudioLab.Server.Media;

namespace AudioLab.Server.Transcription;

/// <summary>The transcription routes (D97): parse, call <see cref="TranscriptionService"/>, return. Behind the door, like the media routes.</summary>
public static class TranscriptionRoutes
{
    /// <summary>Maps the routes of one media file's transcription into <paramref name="routes"/>.</summary>
    public static void Map(IEndpointRouteBuilder routes)
    {
        RouteGroupBuilder group = routes.MapGroup("/media/{id}")
            .AddEndpointFilter<TranscriptionErrorFilter>()
            .AddEndpointFilter<MediaErrorFilter>();
        group.MapPost("/transcription", StartAsync);
        group.MapGet("/transcription", StatusAsync);
        group.MapPost("/transcription/cancel", CancelAsync);
        group.MapPost("/transcription/resume", ResumeAsync);
        group.MapGet("/transcript", TranscriptAsync);

        RouteGroupBuilder speech = routes.MapGroup("/transcription/speech-model").AddEndpointFilter<TranscriptionErrorFilter>();
        speech.MapGet(string.Empty, SpeechModelAsync);
        speech.MapPut(string.Empty, ChooseSpeechModelAsync);
        speech.MapPut("/automatic", ChooseAutomaticAsync);
    }

    private static async Task<IResult> ChooseAutomaticAsync(HttpContext http, TranscriptionService service, CancellationToken cancellationToken)
    {
        if (http.Request.HasJsonContentType())
        {
            try
            {
                AutomaticTranscription? choice = await http.Request.ReadFromJsonAsync(
                    TranscriptJsonContext.Default.AutomaticTranscription, cancellationToken);
                if (choice is not null)
                {
                    return Results.Ok(await service.ChooseAutomaticAsync(http.RequireUser(), choice, cancellationToken));
                }
            }
            catch (Exception exception) when (exception is JsonException or BadHttpRequestException or NotSupportedException)
            {
                // The same response for a missing value, a wrong type or an unknown member.
            }
        }
        return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Send a boolean enabled setting as JSON.");
    }

    private static async Task<IResult> SpeechModelAsync(HttpContext http, TranscriptionService service, CancellationToken cancellationToken)
    {
        return Results.Ok(await service.SpeechModelAsync(http.RequireUser(), cancellationToken));
    }

    private static async Task<IResult> ChooseSpeechModelAsync(HttpContext http, TranscriptionService service, CancellationToken cancellationToken)
    {
        if (!(http.Request.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) ?? false))
        {
            return BadChoice();
        }
        SpeechModelChoice? choice;
        try
        {
            choice = await http.Request.ReadFromJsonAsync(TranscriptJsonContext.Default.SpeechModelChoice, cancellationToken);
        }
        catch (Exception exception) when (exception is JsonException or BadHttpRequestException or NotSupportedException)
        {
            return BadChoice();
        }
        if (choice is null || string.IsNullOrWhiteSpace(choice.Model))
        {
            return BadChoice();
        }
        return Results.Ok(await service.ChooseSpeechModelAsync(http.RequireUser(), choice.Model, cancellationToken));
    }

    private static IResult BadChoice()
    {
        return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Send the speech model to use as JSON: {\"model\": \"id\"}.");
    }

    private static async Task<IResult> StartAsync(HttpContext http, string id, TranscriptionService service, CancellationToken cancellationToken)
    {
        if (!TryParse(id, out MediaId media))
        {
            return NotAnId();
        }
        StartOutcome outcome = await service.StartAsync(http.RequireUser(), media, cancellationToken);
        return outcome.Created
            ? Results.Created($"{http.Request.PathBase}/api/media/{id}/transcription", outcome.Status)
            : Results.Ok(outcome.Status);
    }

    private static async Task<IResult> StatusAsync(HttpContext http, string id, TranscriptionService service, CancellationToken cancellationToken)
    {
        return TryParse(id, out MediaId media)
            ? Results.Ok(await service.StatusAsync(http.RequireUser(), media, cancellationToken))
            : NotAnId();
    }

    private static async Task<IResult> CancelAsync(HttpContext http, string id, TranscriptionService service, CancellationToken cancellationToken)
    {
        return TryParse(id, out MediaId media)
            ? Results.Accepted(null, await service.CancelAsync(http.RequireUser(), media, cancellationToken))
            : NotAnId();
    }

    private static async Task<IResult> ResumeAsync(HttpContext http, string id, TranscriptionService service, CancellationToken cancellationToken)
    {
        return TryParse(id, out MediaId media)
            ? Results.Accepted(null, await service.ResumeAsync(http.RequireUser(), media, cancellationToken))
            : NotAnId();
    }

    private static async Task<IResult> TranscriptAsync(HttpContext http, string id, TranscriptionService service, CancellationToken cancellationToken)
    {
        return TryParse(id, out MediaId media)
            ? Results.Ok(await service.TranscriptAsync(http.RequireUser(), media, cancellationToken))
            : NotAnId();
    }

    private static bool TryParse(string raw, out MediaId id)
    {
        id = default;
        if (!IdRules.IsValid(raw))
        {
            return false;
        }
        id = MediaId.From(raw);
        return true;
    }

    private static IResult NotAnId() => Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "That is not a media id.");
}
