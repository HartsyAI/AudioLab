namespace AudioLab.Web.Session;

/// <summary>The scale of the lanes now, held where everything that maps a pointer to a time reads it: the timeline, and a dragged file.</summary>
public sealed class TimelineZoom
{
    private const double MaximumScale = 544;

    // Keep the grid within browser layout limits even when the last clip is many hours away.
    private const double MaximumWidth = 8_000_000;

    /// <summary>How seconds become pixels.</summary>
    public TimelineGeometry Geometry { get; private set; } = TimelineGeometry.Default;

    /// <summary>Whether to page the arrangement when playback passes an edge.</summary>
    public bool Follow { get; set; }

    /// <summary>Starts a new session at the default scale, limiting the width of very long projects.</summary>
    public void Reset(double length)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        Geometry = TimelineGeometry.Default;
        Limit(length);
        Follow = false;
    }

    /// <summary>Keep a newly extended timeline reachable without changing Follow or zooming back in on shorter edits.</summary>
    public void Limit(double length)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        Geometry = new TimelineGeometry(Math.Min(Geometry.PixelsPerSecond, MaximumWidth / length));
    }

    /// <summary>Changes the scale around the visible playhead, or the centre if it is outside. Zero fits the whole arrangement.</summary>
    public double Change(int step, double width, double length, double left, double position)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        double fit = width / length;
        double playhead = Geometry.X(position) - left;
        double anchor = playhead >= 0 && playhead < width ? playhead : width / 2;
        double seconds = Geometry.Seconds(anchor + left);
        double scale = step switch
        {
            > 0 => Geometry.PixelsPerSecond * 2,
            < 0 => Geometry.PixelsPerSecond / 2,
            _ => fit,
        };
        double maximum = Math.Max(fit, Math.Min(MaximumScale, MaximumWidth / length));
        Geometry = new TimelineGeometry(Math.Clamp(scale, Math.Min(fit, TimelineGeometry.Default.PixelsPerSecond), maximum));
        return step == 0 ? 0 : Math.Clamp(Geometry.X(seconds) - anchor, 0, Math.Max(0, Geometry.Width(length) - width));
    }

    /// <summary>Leaves a visible playhead alone. After a seek, loop or page turn, leave space behind it for context.</summary>
    public double? Page(double position, double left, double width)
        => Follow ? Reveal(position, left, width) : null;

    /// <summary>Reveals an explicit jump even when continuous playback following is off.</summary>
    public double? Reveal(double position, double left, double width)
    {
        double at = Geometry.X(position);
        if (width <= 0 || (at >= left && at < left + width))
        {
            return null;
        }
        return Math.Max(0, at - width / 8);
    }
}
