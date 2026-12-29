using System.Globalization;

namespace MomentumGroves.Core.Training;

public static class ExerciseWeight
{
    /// <summary>Parses an unsigned decimal kilogram entry with either decimal separator.</summary>
    /// <param name="text">Entered weight.</param>
    /// <param name="kg">Parsed kilograms on success.</param>
    /// <returns>Whether the value is valid.</returns>
    public static bool TryParse(string? text, out decimal kg)
    {
        return decimal.TryParse(text?.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out kg);
    }
}
