using System.Text.Json;
using AudioLab.Core.Api;
using AudioLab.Core.Model;
using AudioLab.Server.Doors;
using AudioLab.Server.Media;
using AudioLab.Server.Routes;

namespace AudioLab.Server.Render;

/// <summary>The export routes: parse, call <see cref="ExportService"/>, stream the answer. Behind the door, so the owner is its user.</summary>
public static class ExportRoutes
{
    /// <summary>Maps <c>/projects/{id}/export</c> into <paramref name="routes"/>, a group behind the door filter.</summary>
    public static void Map(IEndpointRouteBuilder routes)
    {
        RouteGroupBuilder export = routes.MapGroup("/projects/{id}/export")
            .AddEndpointFilter<StoreErrorFilter>()
            .AddEndpointFilter<ExportErrorFilter>();
        export.MapPost("/mix", MixAsync);
        export.MapPost("/stems", StemsAsync);
        export.MapPost("/beat", BeatAsync).AddEndpointFilter<MediaErrorFilter>();
        export.MapPost("/instrument/{track}", InstrumentAsync).AddEndpointFilter<MediaErrorFilter>();
    }

    private static Task<IResult> InstrumentAsync(
        HttpContext http, string id, string track, ExportService service, MediaService media, CancellationToken cancellationToken)
    {
        if (!IdRules.IsValid(track))
        {
            return Task.FromResult(Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "That is not a track id."));
        }
        return StoreAsync(http, id, media, cancellationToken,
            (user, project, token) => service.PrepareInstrumentAsync(user, project, TrackId.From(track), token));
    }

    private static Task<IResult> BeatAsync(
        HttpContext http, string id, double start, int repeats, ExportService service, MediaService media, CancellationToken cancellationToken)
    {
        return StoreAsync(http, id, media, cancellationToken,
            (user, project, token) => service.PrepareBeatAsync(user, project, start, repeats, token));
    }

    private static async Task<IResult> StoreAsync(
        HttpContext http, string id, MediaService media, CancellationToken cancellationToken,
        Func<UserId, ProjectId, CancellationToken, Task<PreparedExport>> prepare)
    {
        if (!IdRules.IsValid(id))
        {
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "That is not a project id.");
        }
        UserId user = http.RequireUser();
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using PreparedExport export = await prepare(user, ProjectId.From(id), stop.Token);
        MediaRecord saved = await RenderedMedia.StoreAsync(user, export, media, stop);
        return Results.Created($"{http.Request.PathBase}/api/media/{saved.Id.Value}", MediaSummary.Of(saved));
    }

    private static Task<IResult> MixAsync(HttpContext http, string id, ExportService service, CancellationToken cancellationToken)
    {
        return StreamAsync(http, id, ExportKind.Mix, service, cancellationToken);
    }

    private static Task<IResult> StemsAsync(HttpContext http, string id, ExportService service, CancellationToken cancellationToken)
    {
        return StreamAsync(http, id, ExportKind.Stems, service, cancellationToken);
    }

    private static bool HasBody(HttpContext http) => http.Request.ContentLength is not (null or 0) || !string.IsNullOrEmpty(http.Request.ContentType);

    // Read here and not bound by the framework, so that a body that is not an export request is refused as bad_options like any other
    // option that is wrong, in the same shape, and not as a bare 400.
    private static async Task<ExportRequest?> ReadRequestAsync(HttpContext http, CancellationToken cancellationToken)
    {
        if (!HasBody(http))
        {
            return null;
        }
        try
        {
            return await http.Request.ReadFromJsonAsync(ApiJsonContext.Default.ExportRequest, cancellationToken);
        }
        catch (JsonException exception)
        {
            throw new ExportRefusedException(ExportRefusal.BadOptions, $"The body is not a valid export request: {exception.Message}");
        }
    }

    // Everything that can refuse has run before the first byte; after it the filter can only cut the connection.
    private static async Task<IResult> StreamAsync(
        HttpContext http,
        string id,
        ExportKind kind,
        ExportService service,
        CancellationToken cancellationToken)
    {
        if (!IdRules.IsValid(id))
        {
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "That is not a project id.");
        }
        if (HasBody(http) && !http.Request.HasJsonContentType())
        {
            return Results.Problem(
                statusCode: StatusCodes.Status415UnsupportedMediaType,
                title: "Send the options as JSON with the content type application/json.");
        }
        ExportRequest? body = await ReadRequestAsync(http, cancellationToken);
        using PreparedExport export = await service.PrepareAsync(http.RequireUser(), ProjectId.From(id), kind, body, cancellationToken);
        AttachmentResponse.Apply(http.Response, export.ContentType, export.FileName, export.Length);
        await export.WriteAsync(http.Response.Body);
        return Results.Empty;
    }

}
