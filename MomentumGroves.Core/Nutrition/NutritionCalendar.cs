using System.Globalization;

namespace MomentumGroves.Core.Nutrition;

public static class NutritionCalendar
{
    public const string Key = "sunhed.nutrition-breaks.v1";
    public static IReadOnlyList<string> Defaults { get; } = Array.AsReadOnly(new[] { "12-24", "12-31", "01-01" });

    /// <summary>Validates an ISO date or recurring month and day, including leap day.</summary>
    /// <param name="key">Calendar setting supplied by an editor.</param>
    /// <returns>Whether the date can occur.</returns>
    public static bool Valid(string? key)
    {
        var date = key?.Length == 5 ? "2000-" + key : key;
        return DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    }

    /// <summary>Matches a local diary day without converting through a time zone.</summary>
    /// <param name="date">ISO calendar day.</param>
    /// <param name="dates">Saved exclusions. Only an absent document inherits defaults.</param>
    /// <returns>Whether nutrition assessments and balances must omit the day.</returns>
    public static bool Excluded(string date, IEnumerable<string>? dates)
    {
        return date.Length == 10 && (dates ?? Defaults).Any(key => key == date || key == date[5..]);
    }

    /// <summary>Returns seasonal copy independently of whether the user restored assessment.</summary>
    /// <param name="date">Selected ISO diary day.</param>
    /// <returns>Seasonal greeting or an empty string.</returns>
    public static string Greeting(string date)
    {
        return date.Length == 10 ? date[5..] switch
        {
            "12-24" => "🎄 Merry Christmas! ❄️",
            "12-31" => "🎆 Happy New Year’s Eve! ✨",
            "01-01" => "✨ Happy New Year! 🎉",
            _ => ""
        } : "";
    }
}
