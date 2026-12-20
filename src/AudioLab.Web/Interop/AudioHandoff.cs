using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace AudioLab.Web.Interop;

/// <summary>The window messaging and file input boundary for an incoming audio file.</summary>
[SupportedOSPlatform("browser")]
public sealed partial class AudioHandoff : IAudioHandoff
{
    /// <inheritdoc />
    public void Listen() => Start();

    /// <inheritdoc />
    public string Source() => Origin();

    /// <inheritdoc />
    public bool Take() => Claim();

    /// <inheritdoc />
    public void Finish(string status) => End(status);

    [JSImport("globalThis.audioLabReceive.listen")]
    private static partial void Start();

    [JSImport("globalThis.audioLabReceive.source")]
    private static partial string Origin();

    [JSImport("globalThis.audioLabReceive.take")]
    private static partial bool Claim();

    [JSImport("globalThis.audioLabReceive.finish")]
    private static partial void End(string status);
}
