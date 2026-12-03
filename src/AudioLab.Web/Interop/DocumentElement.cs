using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace AudioLab.Web.Interop;

/// <summary>The page's root element, one proxy that every interop class borrows at each use and none keeps or disposes.</summary>
/// <remarks>
/// The runtime hands out one JSObject per JS object, so a class that disposed its proxy of the root element disposed every other
/// class's too. A proxy that something disposed anyway, such as an event target that was the root, is queried again.
/// </remarks>
[SupportedOSPlatform("browser")]
internal static partial class DocumentElement
{
    private static JSObject? _element;

    /// <summary>The root element's proxy, live; callers must not keep it or dispose it.</summary>
    public static JSObject Current()
    {
        if (_element is null || _element.IsDisposed)
        {
            _element = Query("html");
        }
        return _element;
    }

    [JSImport("globalThis.document.querySelector")]
    private static partial JSObject Query(string selector);
}
