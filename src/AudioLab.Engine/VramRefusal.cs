namespace AudioLab.Engine;

/// <summary>Why a shared device cannot accept a new model. The message can be shown to the person who asked.</summary>
public sealed class VramRefusal(string reason) : InvalidOperationException(reason);
