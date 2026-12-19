namespace AudioLab.Server.Tests;

/// <summary>Keep other server tests from starving the active reader during the one-second send deadline.</summary>
[CollectionDefinition(nameof(HubTimingCollection), DisableParallelization = true)]
public sealed class HubTimingCollection
{
}
