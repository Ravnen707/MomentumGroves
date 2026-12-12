using System.Text.Json.Serialization;

namespace MomentumGroves.Mobile.DTO;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(UpdateRelease))]
internal partial class UpdateJsonContext : JsonSerializerContext;
