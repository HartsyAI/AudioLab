namespace AudioLab.Server.Tests;

/// <summary>A clock that moves only when a test says so, and runs the timers that fall due as it moves.</summary>
public sealed class ManualTimeProvider : TimeProvider
{
    private readonly List<ManualTimer> _timers = [];
    private DateTimeOffset _now = DateTimeOffset.UtcNow;

    /// <summary>Protects clock changes, timer deadlines and callback ownership as a single operation.</summary>
    internal object Sync { get; } = new();

    public override DateTimeOffset GetUtcNow()
    {
        lock (Sync)
        {
            return _now;
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ManualTimer timer = new(this, callback, state);
        lock (Sync)
        {
            timer.Change(dueTime, period);
            _timers.Add(timer);
        }
        return timer;
    }

    public void Advance(TimeSpan by)
    {
        DateTimeOffset target = GetUtcNow() + by;
        while (true)
        {
            ManualTimer? next;
            lock (Sync)
            {
                next = _timers.Where(timer => timer.Due is { } due && due <= target).OrderBy(timer => timer.Due).FirstOrDefault();
                if (next is null)
                {
                    _now = target;
                    return;
                }
                _now = next.Due!.Value;
                next.Claim();
            }
            next.Fire();
        }
    }

    /// <summary>How long until the next armed timer is due, or null when none is armed.</summary>
    public TimeSpan? NextTimerDelay
    {
        get
        {
            lock (Sync)
            {
                DateTimeOffset[] due = [.. _timers.Where(timer => timer.Due is not null).Select(timer => timer.Due!.Value)];
                return due.Length == 0 ? null : due.Min() - _now;
            }
        }
    }

    /// <summary>How many timers are armed.</summary>
    public int PendingTimers
    {
        get
        {
            lock (Sync)
            {
                return _timers.Count(timer => timer.Due is not null);
            }
        }
    }

    /// <summary>Removes a disposed timer while holding the clock lock.</summary>
    internal void Remove(ManualTimer timer) => _timers.Remove(timer);
}
