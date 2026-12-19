using System.Net;
using System.Net.Http.Headers;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text.Json;
using AudioLab.Core.Api;
using AudioLab.Core.Model;
using AudioLab.Web.Services;

namespace AudioLab.Web.Interop;

/// <summary>Leaves the render in a browser blob so a large download never has to fit in WebAssembly memory.</summary>
[SupportedOSPlatform("browser")]
public sealed partial class ExportDownload(ILogger<ExportDownload> logger) : IExportDownload
{
    /// <inheritdoc />
    public async Task SaveAsync(ProjectId project, bool stems, ExportRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        string path = $"api/projects/{project.Value}/export/{(stems ? "stems" : "mix")}";
        using JSObject controller = Create("AbortController");
        using JSObject signal = controller.GetPropertyAsJSObject("signal")!;
        using CancellationTokenRegistration cancel = cancellationToken.Register(() => Abort(controller));
        using JSObject options = Create("Object");
        using JSObject headers = Create("Headers");
        SetHeader(headers, "Content-Type", "application/json");
        options.SetProperty("headers", headers);
        options.SetProperty("method", "POST");
        options.SetProperty("body", JsonSerializer.Serialize(request, ApiJsonContext.Default.ExportRequest));
        options.SetProperty("signal", signal);
        options.SetProperty("mode", "same-origin");
        try
        {
            using JSObject response = await FetchAsync(path, options);
            using JSObject metadata = response.GetPropertyAsJSObject("headers")!;
            if (!response.GetPropertyAsBoolean("ok"))
            {
                using HttpResponseMessage refusal = new((HttpStatusCode)response.GetPropertyAsInt32("status"))
                {
                    Content = new StringContent(await TextAsync(response)),
                };
                if (Header(metadata, "Retry-After") is string retry)
                {
                    refusal.Headers.TryAddWithoutValidation("Retry-After", retry);
                }
                await ApiAnswers.EnsureAsync(refusal, cancellationToken);
            }
            string? disposition = Header(metadata, "Content-Disposition");
            if (!ContentDispositionHeaderValue.TryParse(disposition, out ContentDispositionHeaderValue? attachment)
                || attachment.DispositionType != "attachment")
            {
                throw new InvalidDataException("The server did not return a download. Check your session and try again.");
            }
            using JSObject blob = await BlobAsync(response);
            cancellationToken.ThrowIfCancellationRequested();
            if (blob.GetPropertyAsString("type") != (stems ? "application/zip" : "audio/wav")
                || blob.GetPropertyAsDouble("size") <= 0)
            {
                throw new InvalidDataException("The export did not contain the expected file.");
            }
            string name = attachment.FileNameStar ?? attachment.FileName?.Trim('"') ?? (stems ? "stems.zip" : "mix.wav");
            SaveBlob(blob, name);
        }
        catch (JSException exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            logger.LogWarning(exception, "Browser export failed");
            throw new IOException("The export was interrupted. Check the connection and try again.", exception);
        }
    }

    private static JSObject Create(string type)
    {
        using JSObject constructor = JSHost.GlobalThis.GetPropertyAsJSObject(type)!;
        return AudioImports.Construct(constructor, []);
    }

    private static void SaveBlob(JSObject blob, string name)
    {
        using JSObject link = CreateElement("a");
        string url = CreateUrl(blob);
        try
        {
            link.SetProperty("href", url);
            link.SetProperty("download", name);
            Click(link);
        }
        finally
        {
            _ = ReleaseAsync(url);
        }
    }

    // The browser needs time to start reading. Close the dialog as soon as the download is handed off.
    private static async Task ReleaseAsync(string url)
    {
        await Task.Delay(TimeSpan.FromSeconds(1));
        RevokeUrl(url);
    }

    [JSImport("globalThis.fetch")]
    [return: JSMarshalAs<JSType.Promise<JSType.Object>>]
    private static partial Task<JSObject> FetchAsync(string url, JSObject options);

    [JSImport("globalThis.AbortController.prototype.abort.call")]
    private static partial void Abort(JSObject controller);

    [JSImport("globalThis.Headers.prototype.set.call")]
    private static partial void SetHeader(JSObject headers, string name, string value);

    [JSImport("globalThis.Headers.prototype.get.call")]
    private static partial string? Header(JSObject headers, string name);

    [JSImport("globalThis.Response.prototype.blob.call")]
    [return: JSMarshalAs<JSType.Promise<JSType.Object>>]
    private static partial Task<JSObject> BlobAsync(JSObject response);

    [JSImport("globalThis.Response.prototype.text.call")]
    [return: JSMarshalAs<JSType.Promise<JSType.String>>]
    private static partial Task<string> TextAsync(JSObject response);

    [JSImport("globalThis.document.createElement")]
    private static partial JSObject CreateElement(string tag);

    [JSImport("globalThis.HTMLElement.prototype.click.call")]
    private static partial void Click(JSObject element);

    [JSImport("globalThis.URL.createObjectURL")]
    private static partial string CreateUrl(JSObject blob);

    [JSImport("globalThis.URL.revokeObjectURL")]
    private static partial void RevokeUrl(string url);
}
