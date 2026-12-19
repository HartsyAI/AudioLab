namespace AudioLab.Web.Session;

/// <summary>The visible interval of the arrangement as fractions of the full lane width.</summary>
public readonly record struct OverviewWindow(double Left, double Width)
{
    /// <summary>Clamps the window to the arrangement even when all the content fits.</summary>
    public static OverviewWindow From(double left, double width, double total)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(total);
        double fraction = Math.Clamp(width / total, 0, 1);
        return new OverviewWindow(Math.Clamp(left / total, 0, 1 - fraction), fraction);
    }

    /// <summary>Preserves the grab point inside the window. A click outside centres the view there.</summary>
    public double Grab(double position) => position >= Left && position <= Left + Width ? position - Left : Width / 2;

    /// <summary>Returns an absolute scroll offset for a grab or keyboard step.</summary>
    public double Scroll(double position, double grab, double total) => Math.Clamp(position - grab, 0, 1 - Width) * total;
}
