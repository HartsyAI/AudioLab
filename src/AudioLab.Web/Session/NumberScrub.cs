namespace AudioLab.Web.Session;

/// <summary>A vertical drag or a key press on a number control (7.5's number field): it works out the value it ends at and sends nothing.</summary>
/// <remarks>
/// A number has no travel to map a drag onto, so the drag counts steps: one step for every <see cref="PixelsPerStep"/> pixels up, a tenth of
/// a step with Shift. It follows the pointer's moves, so Shift part way through slows the rest without a jump; the caller sends the result
/// once, on release.
/// </remarks>
public sealed class NumberScrub
{
    /// <summary>The pixels of vertical travel that move the value by one step.</summary>
    public const double PixelsPerStep = 2;

    /// <summary>How much of a normal step a fine one is.</summary>
    public const double FineFactor = 0.1;

    /// <summary>How many steps a page key moves the value.</summary>
    public const double PageSteps = 10;

    private readonly double _start;

    private readonly double _startY;

    private readonly NumberRange _range;

    private double _lastY;

    private double _exact;

    /// <summary>Starts at a press <paramref name="y"/> pixels down the page, on a control showing <paramref name="value"/>.</summary>
    public NumberScrub(NumberRange range, double value, double y)
    {
        _range = range;
        _start = range.Clamp(value);
        _exact = _start;
        Value = _start;
        _startY = y;
        _lastY = y;
    }

    /// <summary>The value the drag would send if released now.</summary>
    public double Value { get; private set; }

    /// <summary>Whether the pointer has travelled far enough for this to be a drag and not a click.</summary>
    public bool Active { get; private set; }

    /// <summary>Moves the pointer to <paramref name="y"/> pixels down the page; up is more.</summary>
    /// <param name="y">The pointer's height.</param>
    /// <param name="fine">Whether the movement counts a tenth as much.</param>
    public void Move(double y, bool fine)
    {
        Active |= Math.Abs(y - _startY) >= ValueGesture.Threshold;
        if (Active)
        {
            double step = _range.Step * (fine ? FineFactor : 1);
            _exact = _range.Clamp(_exact + ((_lastY - y) / PixelsPerStep * step));
            Value = _range.Clamp(_range.Round(_exact));
        }
        _lastY = y;
    }

    /// <summary>Releases: the value to send, or null when it ended where it began, so undo is left as it was.</summary>
    public double? Commit() => Active && Value != _start ? Value : null;

    /// <summary>Where a key puts a number at <paramref name="value"/>, or null when the key is not one that steps it.</summary>
    /// <param name="range">The number's range and step.</param>
    /// <param name="key">The key as the browser names it.</param>
    /// <param name="fine">Whether Shift is held, which makes an arrow key's step a tenth as big.</param>
    /// <param name="value">The number now.</param>
    public static double? Step(NumberRange range, string key, bool fine, double value)
    {
        ArgumentNullException.ThrowIfNull(key);
        double small = range.Step * (fine ? FineFactor : 1);
        double? target = key switch
        {
            "ArrowUp" => value + small,
            "ArrowDown" => value - small,
            "PageUp" => value + (range.Step * PageSteps),
            "PageDown" => value - (range.Step * PageSteps),
            _ => null,
        };
        return target is { } next ? range.Clamp(range.Round(next)) : null;
    }
}
