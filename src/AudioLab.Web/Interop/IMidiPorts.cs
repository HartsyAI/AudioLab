namespace AudioLab.Web.Interop;

/// <summary>Browser inputs shared only for the lifetime of one piano roll selection.</summary>
internal interface IMidiPorts : IAsyncDisposable
{
    /// <summary>Input names from a single permission request.</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>Open a single input and forward short messages until focus loss, device removal or disposal.</summary>
    public Task ListenAsync(int index, Action<int, int, int, double> receive, Action disconnect);
}
