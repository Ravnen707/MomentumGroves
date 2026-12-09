using System.Data.Common;

namespace MomentumGroves.Infrastructure.Mapping;

public static class DbReaderExtensions
{
    /// <summary>
    /// Reads an optional numeric value while preserving database nulls.
    /// </summary>
    /// <param name="reader">The reader positioned at the current database row.</param>
    /// <param name="ordinal">The numeric column index.</param>
    /// <returns>The stored amount, or null when the database value is null.</returns>
    public static double? GetNullableDouble(this DbDataReader reader, int ordinal)
    {
        return reader.IsDBNull(ordinal) ? null : reader.GetDouble(ordinal);
    }
}
