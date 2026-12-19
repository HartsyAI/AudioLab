namespace AudioLab.Core.Model;

/// <summary>Separate only the complete audio frames inside this interval. The instrumental combines all non-vocal sources.</summary>
public sealed record StemRequest(string Model, double Offset, double Length, IReadOnlyList<string> Outputs);
