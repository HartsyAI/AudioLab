namespace AudioLab.Core.Api;

/// <summary>The recorded clip and the project revision that contains it.</summary>
public sealed record MidiTakeResult(string Clip, long Revision);
