using System.Globalization;
using AudioLab.Core.Model;

namespace AudioLab.Web.Session;

/// <summary>How the counter writes and reads the tempo and the time signature; the server's validator decides what is in range.</summary>
public static class TempoText
{
    /// <summary>The tempo's bounds for a drag or a key, the validator's own, with a step of one beat a minute kept to two decimals.</summary>
    public static NumberRange BpmRange { get; } = new(ProjectLimits.MinBpm, ProjectLimits.MaxBpm, 1, 2);

    /// <summary>A tempo as the counter writes it, such as 120.00.</summary>
    public static string Bpm(double bpm) => bpm.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>A time signature as the counter writes it, such as 4/4.</summary>
    public static string Meter(TimeSignature signature) =>
        string.Create(CultureInfo.InvariantCulture, $"{signature.Numerator}/{signature.Denominator}");

    /// <summary>Reads a typed tempo: a finite number with a point for decimals.</summary>
    public static bool TryParseBpm(string text, out double bpm)
    {
        ArgumentNullException.ThrowIfNull(text);
        return double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out bpm) && double.IsFinite(bpm);
    }

    /// <summary>Reads a typed time signature: two whole numbers with a slash between them, such as 6/8.</summary>
    public static bool TryParseMeter(string text, out int numerator, out int denominator)
    {
        ArgumentNullException.ThrowIfNull(text);
        numerator = 0;
        denominator = 0;
        string[] parts = text.Split('/', StringSplitOptions.TrimEntries);
        return parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out numerator)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out denominator);
    }
}
