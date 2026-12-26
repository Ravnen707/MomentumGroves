namespace MomentumGroves.Core.Nutrition;

public static class FoodLibraryRules
{
    public const int PageSize = 10;

    /// <summary>Removes surrounding whitespace and treats an empty search as browsing.</summary>
    /// <param name="query">The entered library search text.</param>
    /// <returns>The term used for matching and tracking query changes.</returns>
    public static string NormalizeQuery(string? query)
    {
        return query?.Trim() ?? "";
    }

    /// <summary>Filters the entire in-memory library before paging in stable name order.</summary>
    /// <typeparam name="TEntry">The type of library entry.</typeparam>
    /// <param name="entries">All available entries in source order.</param>
    /// <param name="name">Selects the searchable name.</param>
    /// <param name="query">The normalized name fragment.</param>
    /// <param name="offset">The number of matches already returned.</param>
    /// <returns>One page and the next offset only when another match exists.</returns>
    public static (TEntry[] Items, int? NextOffset) SearchPage<TEntry>(IEnumerable<TEntry> entries,
        Func<TEntry, string> name, string query, int offset)
    {
        var matches = entries.Where(item => name(item).Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderBy(name).Skip(offset).Take(PageSize + 1).ToArray();
        if (matches.Length <= PageSize)
        {
            return (matches, null);
        }

        return (matches[..PageSize], offset + PageSize);
    }
}
