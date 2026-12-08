using System.Text.Json;

namespace MomentumGroves.Data.TrainingImages;

/// <summary>
/// Compares image references in training JSON with available image names.
/// </summary>
internal static class TrainingImageReferences
{
    private const string ImagePathPrefix = "/TrainingImages/";

    /// <summary>
    /// Finds distinct local image paths whose decoded filenames are absent from storage.
    /// </summary>
    /// <param name="json">The training state JSON, or null when no training state exists.</param>
    /// <param name="imageNames">The available image names and their lookup comparer.</param>
    /// <returns>The missing references using the original paths from the training state.</returns>
    /// <exception cref="JsonException">The training state contains invalid JSON.</exception>
    internal static HashSet<string> FindMissing(string? json, IReadOnlySet<string> imageNames)
    {
        var missing = new HashSet<string>(StringComparer.Ordinal);
        if (json is not null)
        {
            using var document = JsonDocument.Parse(json);
            CollectMissing(document.RootElement, imageNames, missing);
        }

        return missing;
    }

    /// <summary>
    /// Traverses arrays and objects in the training JSON to collect missing local image paths.
    /// </summary>
    /// <param name="node">The JSON value to inspect.</param>
    /// <param name="imageNames">The available image names.</param>
    /// <param name="missing">The set that receives the missing paths.</param>
    private static void CollectMissing(JsonElement node, IReadOnlySet<string> imageNames, HashSet<string> missing)
    {
        if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in node.EnumerateArray())
            {
                CollectMissing(item, imageNames, missing);
            }
        }
        else if (node.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in node.EnumerateObject())
            {
                if (property.NameEquals("image") && property.Value.ValueKind == JsonValueKind.String &&
                    property.Value.GetString() is { } path && path.StartsWith(ImagePathPrefix, StringComparison.Ordinal) &&
                    !imageNames.Contains(Uri.UnescapeDataString(path[ImagePathPrefix.Length..])))
                {
                    missing.Add(path);
                }
                else
                {
                    CollectMissing(property.Value, imageNames, missing);
                }
            }
        }
    }
}
