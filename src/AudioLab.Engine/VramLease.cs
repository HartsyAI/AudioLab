namespace AudioLab.Engine;

/// <summary>A model reservation. A pending load excludes other loads while the device reading still includes its memory.</summary>
public sealed class VramLease : IDisposable
{
    private readonly Action<VramLease> _loaded;
    private readonly Action<VramLease> _release;
    private int _state;

    internal VramLease(VramRequest request, Action<VramLease> loaded, Action<VramLease> release)
    {
        Request = request;
        _loaded = loaded;
        _release = release;
    }

    /// <summary>The model and device this lease guards.</summary>
    public VramRequest Request { get; }

    /// <summary>Call once the model's allocation is reflected in the device's free bytes.</summary>
    public void MarkLoaded()
    {
        int previous = Interlocked.CompareExchange(ref _state, 1, 0);
        ObjectDisposedException.ThrowIf(previous == 2, this);
        if (previous == 0)
        {
            _loaded(this);
        }
    }

    /// <summary>Releases the reservation after an unsuccessful load or after unloading the resident model.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _state, 2) != 2)
        {
            _release(this);
        }
    }
}
