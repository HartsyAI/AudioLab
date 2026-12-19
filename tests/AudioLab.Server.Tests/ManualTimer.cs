namespace AudioLab.Server.Tests;

/// <summary>A one-shot timer of <see cref="ManualTimeProvider"/>; it fires when the clock reaches its due time.</summary>
public sealed class ManualTimer(ManualTimeProvider provider, TimerCallback callback, object? state) : ITimer
{
    private int _callbacks;
    private bool _disposed;
    private TaskCompletionSource? _drain;

    /// <summary>The deadline, read under the provider lock.</summary>
    internal DateTimeOffset? Due { get; private set; }

    public bool Change(TimeSpan dueTime, TimeSpan period)
    {
        lock (provider.Sync)
        {
            if (_disposed)
            {
                return false;
            }
            Due = dueTime == Timeout.InfiniteTimeSpan ? null : provider.GetUtcNow() + dueTime;
            return true;
        }
    }

    /// <summary>Claims this tick under the clock lock before the callback runs outside it.</summary>
    internal void Claim()
    {
        Due = null;
        _callbacks++;
    }

    /// <summary>Runs one claimed tick and releases any waiter even if the callback fails.</summary>
    internal void Fire()
    {
        try
        {
            callback(state);
        }
        finally
        {
            lock (provider.Sync)
            {
                if (--_callbacks == 0)
                {
                    _drain?.TrySetResult();
                }
            }
        }
    }

    public void Dispose()
    {
        lock (provider.Sync)
        {
            _disposed = true;
            Due = null;
            provider.Remove(this);
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (provider.Sync)
        {
            Dispose();
            if (_callbacks == 0)
            {
                return ValueTask.CompletedTask;
            }
            _drain ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return new ValueTask(_drain.Task);
        }
    }
}
