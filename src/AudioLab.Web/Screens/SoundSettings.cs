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

    internal string? Error(double max, int limit = 100) => Duration < 1 || Duration > max ? $"Choose a duration from 1 to {max} seconds."
        : limit > 0 && (Integer(Steps) < 1 || Integer(Steps) > limit) ? $"Enter 1 to {limit} steps."
        : Seed.Length > 0 && Integer(Seed) < 0 ? "Leave seed blank or enter a whole number from 0 to 2147483647." : null;

    internal GenerateSound Request(string model, string prompt, double? bpm, int? numerator = null, string? lyrics = null)
    {
        string description = prompt.Trim();
        bool ace = model == "acestep";
        int? tempo = Tempo && bpm is { } value ? (int)Math.Round(value, MidpointRounding.AwayFromZero) : null;
        if (!ace && tempo is not null && !HasTempo().IsMatch(description))
        {
            description += $", {tempo} BPM";
        }
        int steps = Integer(Steps);
        return new GenerateSound(model, description, Duration, GenerateSound.StepLimit(model) > 0 && steps != 8 ? steps : null,
            Seed.Length == 0 ? null : Integer(Seed), ace && !string.IsNullOrWhiteSpace(lyrics) ? lyrics.Trim() : null,
            ace ? tempo : null, ace && tempo is not null && numerator is 2 or 3 or 4 or 6 ? numerator : null);
    }

    [GeneratedRegex(@"\bBPM\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HasTempo();
}
