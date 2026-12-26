using System.Text.Json;
using MomentumGroves.Mobile.Data;

namespace MomentumGroves.Infrastructure.Serialization;

public static class SupabaseJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Decodes a JSON response using the web contract's property names.
    /// </summary>
    /// <typeparam name="TResponse">The response shape.</typeparam>
    /// <param name="json">The returned JSON.</param>
    /// <returns>The decoded document.</returns>
    public static TResponse ReadNutrition<TResponse>(string json) where TResponse : class
    {
        return JsonSerializer.Deserialize<TResponse>(json, Options)
            ?? throw new DataStoreException("Supabase returned no nutrition data.");
    }

    /// <summary>
    /// Converts JSON to plain CLR values understood by the Supabase SDK serializer.
    /// </summary>
    /// <param name="value">The value whose JSON types must be preserved.</param>
    /// <returns>A serializer-independent RPC value.</returns>
    public static object? ToRpcValue(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.Object => value.EnumerateObject().ToDictionary(item => item.Name, item => ToRpcValue(item.Value)),
            JsonValueKind.Array => value.EnumerateArray().Select(ToRpcValue).ToArray(),
            JsonValueKind.Number when value.TryGetInt64(out var integer) => integer,
            JsonValueKind.Number when value.TryGetDecimal(out var number) => number,
            JsonValueKind.Number => value.GetDouble(),
            JsonValueKind.String => value.GetString(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null
        };
    }
}
