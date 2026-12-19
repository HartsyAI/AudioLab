using System.Globalization;
using System.Text.RegularExpressions;
using AudioLab.Core.Model;

namespace AudioLab.Web.Screens;

/// <summary>The description drives Stable Audio directly. Instrumentals can include the session tempo in the prompt.</summary>
internal sealed partial record SoundSettings(string Seconds = "5", string Steps = "8", string Seed = "", bool Tempo = false)
{
    private double Duration => double.TryParse(Seconds, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value)
        && double.IsFinite(value) ? value : 0;

    private static int Integer(string input) => int.TryParse(input, NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value : -1;

    internal string? Error(double max) => Duration < 1 || Duration > max ? $"Choose a duration from 1 to {max} seconds."
        : Integer(Steps) is < 1 or > 100 ? "Enter 1 to 100 steps."
        : Seed.Length > 0 && Integer(Seed) < 0 ? "Leave seed blank or enter a whole number from 0 to 2147483647." : null;

    internal GenerateSound Request(string model, string prompt, double? bpm)
    {
        string description = prompt.Trim();
        if (Tempo && bpm is { } tempo && !HasTempo().IsMatch(description))
        {
            description += $", {Math.Round(tempo, MidpointRounding.AwayFromZero)} BPM";
        }
        int steps = Integer(Steps);
        return new GenerateSound(model, description, Duration, model == "stableaudio" && steps != 8 ? steps : null,
            Seed.Length == 0 ? null : Integer(Seed));
    }

    [GeneratedRegex(@"\bBPM\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HasTempo();
}
