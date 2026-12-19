namespace AudioLab.Web.Session;

/// <summary>Chooses how far apart the labels of the time ruler are, so they stay readable at any scale.</summary>
public static class TimeTicks
{
    private const double MinimumLabelSpacing = 64;

    private static readonly double[] _steps = [1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600];

    /// <summary>The seconds between labels: the smallest step whose labels are at least 64 pixels apart.</summary>
    public static double Step(TimelineGeometry geometry)
    {
        foreach (double step in _steps)
        {
            if (geometry.Width(step) >= MinimumLabelSpacing)
            {
                return step;
            }
        }
        return _steps[^1];
    }

    /// <summary>The times that carry a label, from 0 up to <paramref name="endSeconds"/>.</summary>
    public static IEnumerable<double> Times(TimelineGeometry geometry, double endSeconds)
    {
        // A distant marker can extend a song far past the bar grid. Keep the same budget on both rulers.
        double minimum = Math.Max(endSeconds / (BarGrid.MaximumBars - 1), Math.Max(Step(geometry), geometry.Seconds(MinimumLabelSpacing)));
        double step = _steps.FirstOrDefault(value => value >= minimum);
        if (step == 0)
        {
            step = Math.Ceiling(minimum / _steps[^1]) * _steps[^1];
        }
        for (int index = 0; index < BarGrid.MaximumBars && index * step <= endSeconds; index++)
        {
            yield return index * step;
        }
    }
}
