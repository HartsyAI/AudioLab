namespace AudioLab.Web.Interop;

/// <summary>A browser-scoped destination, held only while the output dialog is open.</summary>
internal sealed record AudioOutput(string Id, string Name)
{
    internal static readonly AudioOutput Default = new(string.Empty, "System default");
}
