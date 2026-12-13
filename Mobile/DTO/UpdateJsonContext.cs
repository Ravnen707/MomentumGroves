using System.Text.Json.Serialization;

namespace MomentumGroves.Mobile.DTO;

/// <summary>Provides source-generated JSON metadata for reading camel-case release records in trimmed Android builds.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(UpdateRelease))]
internal partial class UpdateJsonContext : JsonSerializerContext;