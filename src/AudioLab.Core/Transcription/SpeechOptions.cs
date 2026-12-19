using System.Text.Json.Serialization;

namespace AudioLab.Core.Transcription;

/// <summary>A multilingual Whisper job's source language and whether its result should be in English.</summary>
public sealed record SpeechOptions(
    [property: JsonPropertyName("language")] string Language,
    [property: JsonPropertyName("translate")] bool Translate);
