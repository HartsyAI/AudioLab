namespace AudioLab.Server.Configuration;

/// <summary>The Swarm child control channel. Keep its secret out of formatted options and separate from the door.</summary>
public sealed class ChildOptions
{
    /// <summary>The dedicated header for calls from the parent extension only.</summary>
    public const string SecretHeader = "X-AudioLab-Child-Secret";

    /// <summary>The launch secret supplied by the parent in AudioLab__Child__Secret.</summary>
    public string? Secret { get; init; }
}
