namespace AudioLab.Core.Model;

/// <summary>The separation models offered by this server. The response never includes a local path.</summary>
public sealed record StemModels(bool Desktop, bool RootConfigured, IReadOnlyList<StemModel> Models);
