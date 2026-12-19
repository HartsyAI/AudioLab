using System.Globalization;
using AudioLab.Core.Model;
using AudioLab.Core.Rules;

namespace AudioLab.Web.Session;

/// <summary>Maps the catalogue knob's travel to the range set by the instrument rules.</summary>
internal readonly record struct InstrumentDial(InstrumentParameter Setting)
{
    private bool Logarithmic => Setting.Name is "cutoff" or "attack" or "decay" or "release";

    internal string Label => Setting.Name switch
    {
        "mix2" => "Osc 2 mix",
        "detune" => "Detune",
        "cutoff" => "Cutoff",
        "resonance" => "Resonance",
        "filterEnv" => "Filter envelope",
        "attack" => "Attack",
        "decay" => "Decay",
        "sustain" => "Sustain",
        "release" => "Release",
        "gain" => "Gain",
        _ => Setting.Name,
    };

    internal double Position(Instrument sound)
    {
        double value = Setting.Get(sound);
        double travel = Logarithmic
            ? Math.Log(value / Setting.Min) / Math.Log(Setting.Max / Setting.Min)
            : (value - Setting.Min) / (Setting.Max - Setting.Min);
        return 2 * travel - 1;
    }

    internal double Value(double position)
    {
        if (position <= -1 || position >= 1)
        {
            return position < 0 ? Setting.Min : Setting.Max;
        }
        double travel = (position + 1) / 2;
        return Logarithmic
            ? Setting.Min * Math.Pow(Setting.Max / Setting.Min, travel)
            : Setting.Min + travel * (Setting.Max - Setting.Min);
    }

    internal string Display(double position)
    {
        double value = Value(position);
        return Setting.Name switch
        {
            "attack" or "decay" or "release" => FormattableString.Invariant($"{value * 1000:0.#} ms"),
            "cutoff" => FormattableString.Invariant($"{value:0} Hz"),
            "detune" => FormattableString.Invariant($"{value:0.#} ct"),
            "mix2" or "sustain" or "gain" => FormattableString.Invariant($"{value * 100:0.#}%"),
            _ => value.ToString("0.##", CultureInfo.InvariantCulture),
        };
    }
}
