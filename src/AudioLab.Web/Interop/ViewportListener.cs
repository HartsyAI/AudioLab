using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace AudioLab.Web.Interop;

/// <summary>Reports scrolls of one element and window resizes without rerendering the arrangement on every scroll.</summary>
[SupportedOSPlatform("browser")]
internal sealed partial class ViewportListener : IDisposable
{
    private readonly string _id;
    private readonly JSObject _listener;
    private bool _disposed;

    /// <summary>Attaches to an already mounted element.</summary>
    public ViewportListener(string id, Action changed)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(changed);
        _id = id;
        _listener = Bind(press =>
        {
            using (press)
            {
                if (!_disposed)
                {
                    changed();
                }
            }
        }, null);
        using JSObject? element = ById(id);
        if (element is not null)
        {
            Add(element, "scroll", _listener);
        }
        Add(JSHost.GlobalThis, "resize", _listener);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        using JSObject? element = ById(_id);
        if (element is not null)
        {
            Remove(element, "scroll", _listener);
        }
        Remove(JSHost.GlobalThis, "resize", _listener);
        _listener.Dispose();
    }

    [JSImport("globalThis.document.getElementById")]
    private static partial JSObject? ById(string id);

    [JSImport("globalThis.Function.prototype.bind.call")]
    private static partial JSObject Bind([JSMarshalAs<JSType.Function<JSType.Object>>] Action<JSObject> callback, JSObject? thisArgument);

    [JSImport("globalThis.EventTarget.prototype.addEventListener.call")]
    private static partial void Add(JSObject target, string type, JSObject listener);

    [JSImport("globalThis.EventTarget.prototype.removeEventListener.call")]
    private static partial void Remove(JSObject target, string type, JSObject listener);
}
