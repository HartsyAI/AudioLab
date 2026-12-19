namespace AudioLab.Engine;

/// <summary>Admits a child model only on fresh evidence that SwarmUI is idle and that the target device has room.</summary>
public sealed class SwarmVramCoordinator : IVramCoordinator
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, VramLease> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<(string Device, string Model)> _leases = [];
    private readonly Func<string, CancellationToken, Task<VramReading?>> _read;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _freshness;

    /// <summary>The probe must take a new local measurement for every request and use this clock for its timestamp.</summary>
    public SwarmVramCoordinator(Func<string, CancellationToken, Task<VramReading?>> read, TimeProvider clock, TimeSpan freshness)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(freshness, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(freshness, _timeout);
        _read = read;
        _clock = clock;
        _freshness = freshness;
    }

    /// <inheritdoc />
    public async Task<VramLease> AcquireAsync(VramRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(request.Model) || string.IsNullOrWhiteSpace(request.Device)
            || request.Device.Trim() != request.Device || request.RequiredBytes <= 0)
        {
            throw new VramRefusal("A known model, GPU device and memory requirement are needed before loading.");
        }
        VramLease lease = Reserve(request);
        bool granted = false;
        try
        {
            await VerifyAsync(request, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            granted = true;
            return lease;
        }
        finally
        {
            if (!granted)
            {
                lease.Dispose();
            }
        }
    }

    private VramLease Reserve(VramRequest request)
    {
        string device = request.Device;
        (string, string) key = (device.ToUpperInvariant(), request.Model);
        lock (_gate)
        {
            if (_pending.ContainsKey(device) || !_leases.Add(key))
            {
                throw new VramRefusal("The GPU is busy loading a model or this model already has a lease.");
            }
            VramLease lease = new(request, Loaded, Released);
            _pending.Add(device, lease);
            return lease;
        }
    }

    private void Loaded(VramLease lease)
    {
        lock (_gate)
        {
            RemovePending(lease);
        }
    }

    private void Released(VramLease lease)
    {
        lock (_gate)
        {
            RemovePending(lease);
            _leases.Remove((lease.Request.Device.ToUpperInvariant(), lease.Request.Model));
        }
    }

    private void RemovePending(VramLease lease)
    {
        string device = lease.Request.Device;
        if (ReferenceEquals(_pending.GetValueOrDefault(device), lease))
        {
            _pending.Remove(device);
        }
    }

    private async Task VerifyAsync(VramRequest request, CancellationToken cancellationToken)
    {
        using CancellationTokenSource timeout = new(_timeout, _clock);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        long before = _clock.GetTimestamp();
        VramReading? reading;
        try
        {
            reading = await _read(request.Device, linked.Token).WaitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or HttpRequestException or TimeoutException or OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new VramRefusal("GPU availability could not be verified. Try again when SwarmUI is idle.");
        }
        long now = _clock.GetTimestamp();
        if (timeout.IsCancellationRequested || reading is not { } sample || sample.Device != request.Device
            || sample.Timestamp < before || sample.Timestamp > now || _clock.GetElapsedTime(sample.Timestamp, now) > _freshness
            || sample.FreeBytes < 0)
        {
            throw new VramRefusal("A current free-memory reading for the requested GPU is unavailable.");
        }
        if (sample.SwarmIdle != true)
        {
            throw new VramRefusal("SwarmUI has priority. Wait until the GPU is confirmed idle.");
        }
        if (sample.FreeBytes < request.RequiredBytes)
        {
            throw new VramRefusal($"The GPU has {sample.FreeBytes} bytes free. This model needs {request.RequiredBytes} bytes.");
        }
    }
}
