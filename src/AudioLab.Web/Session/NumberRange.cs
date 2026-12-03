namespace AudioLab.Web.Session;

/// <summary>The bounds and the step of a number a control edits, and the decimals a value is kept to.</summary>
/// <param name="Min">The lowest value.</param>
/// <param name="Max">The highest value.</param>
/// <param name="Step">What an arrow key, or a drag of <see cref="NumberScrub.PixelsPerStep"/> pixels, moves the value by.</param>
/// <param name="Decimals">The decimals a value is rounded to, so a fine drag does not send a long fraction.</param>
public readonly record struct NumberRange(double Min, double Max, double Step, int Decimals)
{
    /// <summary>The value held inside the bounds.</summary>
    public double Clamp(double value) => Math.Clamp(value, Min, Max);

    /// <summary>The value rounded to the decimals kept.</summary>
    public double Round(double value) => Math.Round(value, Decimals, MidpointRounding.AwayFromZero);
}
