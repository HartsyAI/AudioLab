using System.Text.Json.Serialization;

namespace AudioLab.Core.Api;

/// <summary>Reports the port the Swarm child bound, over its own standard output after startup.</summary>
/// <param name="AudioLabPort">The listening TCP port on IPv4 loopback.</param>
public sealed record ChildReady([property: JsonPropertyName("audioLabPort")] int AudioLabPort);
