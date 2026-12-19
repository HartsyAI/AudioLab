using System.Globalization;
using AudioLab.Core.Model;

namespace AudioLab.Web.Screens;

/// <summary>Text in the voice dialog stays editable until the user applies valid settings.</summary>
internal sealed record VoiceSettings(string Voice, string Speed = "1", string? Blend = null, string Percent = "50")
{
    internal string Label => Blend is null ? Voice : $"{Voice} + {Blend}";

    private static double Number(string input) =>
        double.TryParse(input, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : -1;

    internal string? Error => Number(Speed) is < 0.25 or > 4 ? "Enter a speed from 0.25 to 4."
        : Blend is not null && Number(Percent) is < 0 or > 100 ? "Enter a percentage from 0 to 100." : null;

    internal GenerateSpeech Request(string model, string text)
    {
        double speed = Number(Speed);
        double weight = Number(Percent) / 100;
        return new GenerateSpeech(model, text, Voice, speed == 1 ? null : speed, Blend, Blend is null || weight == 0.5 ? null : weight);
    }
}
