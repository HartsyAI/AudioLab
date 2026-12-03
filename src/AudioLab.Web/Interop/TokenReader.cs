using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace AudioLab.Web.Interop;

/// <summary>Reads tokens from the root element's computed style through browser built-ins, with no script file.</summary>
[SupportedOSPlatform("browser")]
public sealed partial class TokenReader : ITokenReader
{
    /// <inheritdoc />
    public string Read(string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        using JSObject style = ComputedStyle(DocumentElement.Current());
        return PropertyValue(style, token).Trim();
    }

    [JSImport("globalThis.getComputedStyle")]
    private static partial JSObject ComputedStyle(JSObject element);

    [JSImport("globalThis.CSSStyleDeclaration.prototype.getPropertyValue.call")]
    private static partial string PropertyValue(JSObject style, string name);
}
