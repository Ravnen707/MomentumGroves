using System.Net.Http.Json;
using System.Text.Json;
using MomentumGroves.Helper;
using MomentumGroves.Models;

namespace MomentumGroves.Infrastructure.Serialization;

public static class FoodSyncJson
{
    private static readonly JsonSerializerOptions ImportOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new FlexibleDecimalJsonConverter() }
    };

    /// <summary>
    /// Encodes a food batch using the HTTP JSON defaults used by the desktop sync client.
    /// </summary>
    /// <param name="foods">The food records to transfer.</param>
    /// <returns>The JSON request content.</returns>
    public static JsonContent CreateContent(List<FoodSyncDto> foods)
    {
        return JsonContent.Create(foods);
    }

    /// <summary>
    /// Reads a food batch, accepting legacy numeric strings with either decimal separator.
    /// </summary>
    /// <param name="payload">The submitted JSON batch.</param>
    /// <returns>The food records, or null for a JSON null.</returns>
    /// <exception cref="JsonException">The payload has an invalid shape or numeric value.</exception>
    public static List<FoodSyncDto>? ReadBatch(JsonElement payload)
    {
        return payload.Deserialize<List<FoodSyncDto>>(ImportOptions);
    }
}
