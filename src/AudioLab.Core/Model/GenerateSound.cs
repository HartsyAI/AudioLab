using System.Text.Json.Serialization;

namespace AudioLab.Core.Model;

/// <summary>A description for a text-conditioned sound or instrumental, with duration in seconds.</summary>
public sealed record GenerateSound(
    string Model,
    string Prompt,
    double Duration,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Steps = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Seed = null)
{
    /// <summary>Maximum characters before the engine tokenizes the description.</summary>
    public const int MaxPrompt = 2000;
}
