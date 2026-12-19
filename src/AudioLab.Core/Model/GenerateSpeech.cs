using System.Text.Json.Serialization;

namespace AudioLab.Core.Model;

/// <summary>Speech synthesis from text. The main voice determines pronunciation when blending two speakers.</summary>
public sealed record GenerateSpeech(
    string Model,
    string Text,
    string Voice,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Speed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BlendVoice = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? BlendWeight = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SpeechReference? Reference = null)
{
    /// <summary>Maximum input characters for one synthesis request.</summary>
    public const int MaxText = 2000;
}
