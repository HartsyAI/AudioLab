namespace AudioLab.Web.Interop;

/// <summary>Optional browser audio routing on the live audio context.</summary>
internal interface IAudioOutputs
{
    public bool CanRoute { get; }

    public bool CanPrompt { get; }

    public Task<IReadOnlyList<AudioOutput>> ListAsync();

    public Task<AudioOutput> PromptAsync();

    public Task RouteAsync(string id);
}
