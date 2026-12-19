using System.Text.Json.Serialization;

namespace AudioLab.Core.Api;

/// <summary>Source-generated JSON for the records of the project routes, for the server and for the UI's typed client alike.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
    AllowDuplicateProperties = false,
    NumberHandling = JsonNumberHandling.Strict)]
[JsonSerializable(typeof(ChildReady))]
[JsonSerializable(typeof(SessionInfo))]
[JsonSerializable(typeof(ProjectSummary))]
[JsonSerializable(typeof(ProjectListing))]
[JsonSerializable(typeof(SaveResult))]
[JsonSerializable(typeof(CreateProjectRequest))]
[JsonSerializable(typeof(DuplicateProjectRequest))]
[JsonSerializable(typeof(ExportRequest))]
[JsonSerializable(typeof(MidiImportResult))]
[JsonSerializable(typeof(MidiTake))]
[JsonSerializable(typeof(MidiTakeResult))]
public sealed partial class ApiJsonContext : JsonSerializerContext
{
}
