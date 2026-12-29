using System.Globalization;
using MomentumGroves.Core.Models.Nutrition;

namespace MomentumGroves.Core.Nutrition;

/// <summary>Separates editor precision and display rounding from stored nutrition.</summary>
public static class NutritionPrecision
{
    /// <summary>Matches the Web food editor's two-decimal rounding of the shortest round-trip decimal.</summary>
    /// <param name="value">Measured or calculated nutrient amount.</param>
    /// <returns>The two-decimal editor value, preserving unknown measurements.</returns>
    public static double? Field(double? value)
    {
        // A direct decimal cast can move a value just below a midpoint onto it. Binary rounding can miss 1.005.
        if (value is double amount && decimal.TryParse(amount.ToString("R", CultureInfo.InvariantCulture),
                NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            return (double)Math.Round(number, 2, MidpointRounding.AwayFromZero);
        }

        return value;
    }

    /// <summary>Matches the diary overview's JavaScript toFixed(1) rounding of the stored binary value.</summary>
    /// <param name="value">The measured nutrient or null for unknown.</param>
    /// <returns>The displayed amount at one decimal place, or null for unavailable data.</returns>
    public static double? DisplayAmount(double? value)
    {
        if (value is not double amount || !NutrientValue.IsNonNegative(amount))
        {
            return null;
        }

        // Once adjacent doubles are farther apart than a tenth, rounding cannot change the stored double.
        if (Math.BitIncrement(amount) - amount > 0.1)
        {
            return amount;
        }

        // Multiplication alone can turn a value just below a midpoint (such as 1.15) into an exact tie.
        var tenths = Math.Floor(amount * 10);
        var remainder = Math.FusedMultiplyAdd(amount, 10, -tenths);
        return (remainder >= 0.5 ? tenths + 1 : tenths) / 10;
    }

    /// <summary>Prepares all known values for a two-decimal nutrition summary.</summary>
    /// <param name="values">The source measurements.</param>
    /// <returns>A rounded copy for presentation only.</returns>
    public static Nutrients DisplayValues(Nutrients values)
    {
        return new(Field(values.Kcal), Field(values.Protein), Field(values.Carbs),
            Field(values.Fat), Field(values.Fiber));
    }
}
