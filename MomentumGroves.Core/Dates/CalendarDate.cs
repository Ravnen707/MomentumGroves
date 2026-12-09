using System.Globalization;

namespace MomentumGroves.Core.Dates;

public static class CalendarDate
{
    /// <summary>
    /// Formats a calendar date for date-keyed records and RPC parameters.
    /// </summary>
    /// <param name="date">The calendar date to format.</param>
    /// <returns>The invariant ISO date without a time or offset.</returns>
    public static string ToKey(DateOnly date)
    {
        return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}