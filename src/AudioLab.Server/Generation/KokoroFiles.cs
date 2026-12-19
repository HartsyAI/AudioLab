namespace AudioLab.Server.Generation;

/// <summary>Paths resolved only by the server, never supplied by the caller.</summary>
internal sealed record KokoroFiles(
    string Config, string Weights, string Main, string? Blend, string Gold, string Silver, string? Dictionary, bool British);
