namespace AudioLab.Core.Model;

/// <summary>One installed speaker that has the required pronunciation resources on this server.</summary>
public sealed record SpeechVoice(string Id, string Language);
