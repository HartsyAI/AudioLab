using System.Text.Json.Serialization;

namespace AudioLab.Core.Model;

/// <summary>A sound description or song style, with duration in seconds and optional ACE-Step conditioning.</summary>
public sealed record GenerateSound(
    string Model,
    string Prompt,
    double Duration,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Steps = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Seed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Lyrics = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Bpm = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? BeatsPerBar = null)
{
    /// <summary>Maximum characters before the engine tokenizes the description.</summary>
    public const int MaxPrompt = 2000;

    /// <summary>Maximum number of diffusion steps supported by the selected model.</summary>
    public static int StepLimit(string model) => model switch
    {
        "stableaudio" => 100,
        "acestep" => 20,
        _ => 0,
    };
}
