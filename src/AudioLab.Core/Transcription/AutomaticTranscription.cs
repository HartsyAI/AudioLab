using System.Text.Json.Serialization;

namespace AudioLab.Core.Transcription;

/// <summary>Whether future audio uploads should automatically queue transcription for the signed-in user (D99).</summary>
public sealed record AutomaticTranscription([property: JsonPropertyName("enabled")] bool Enabled);
