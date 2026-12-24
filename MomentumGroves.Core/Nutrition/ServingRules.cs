using System.Globalization;
using MomentumGroves.Core.Models.Nutrition;

namespace MomentumGroves.Core.Nutrition;

/// <summary>Shared validation and nutrition for a fixed-size serving.</summary>
public static class ServingRules
{
    /// <summary>Rounds a nutrition field at the input boundary, retaining unknown values.</summary>
    /// <param name="value">Measured or calculated nutrient amount.</param>
    /// <returns>The amount at the food editor's two-decimal precision.</returns>
    public static double? Field(double? value)
    {
        if (value is double amount && decimal.TryParse(amount.ToString("R", CultureInfo.InvariantCulture),
                NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            return (double)Math.Round(number, 2, MidpointRounding.AwayFromZero);
        }

        return value;
    }

    /// <summary>Prepares nutrient fields for review and storage without rounding the scaling factor.</summary>
    /// <param name="amounts">Values after applying the complete quantity ratio.</param>
    /// <returns>Two-decimal values with missing fields intact.</returns>
    public static Nutrients Fields(Nutrients amounts)
    {
        return new Nutrients(Field(amounts.Kcal), Field(amounts.Protein), Field(amounts.Carbs),
            Field(amounts.Fat), Field(amounts.Fiber));
    }

    /// <summary>Checks the serving definition before resolving its source.</summary>
    /// <param name="name">The entered serving name.</param>
    /// <param name="weight">The quantity in the source unit.</param>
    /// <param name="oneSource">Whether exactly one source was selected.</param>
    /// <exception cref="ArgumentException">The definition cannot describe a serving.</exception>
    public static void Validate(string name, double weight, bool oneSource)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200 || !double.IsFinite(weight) || weight <= 0 || !oneSource)
        {
            throw new ArgumentException("Enter a serving name, a positive quantity in the source unit, and one available source.");
        }
    }

    /// <summary>Calculates one serving while preserving unknown fibre.</summary>
    /// <param name="source">Nutrition for the source weight.</param>
    /// <param name="referenceWeight">Source quantity in the source unit.</param>
    /// <param name="weight">Validated serving quantity in the source unit.</param>
    /// <returns>Serving nutrition at field precision.</returns>
    /// <exception cref="ArgumentException">The source weight or resulting amounts are invalid.</exception>
    public static Nutrients Scale(Nutrients source, double referenceWeight, double weight)
    {
        if (!double.IsFinite(referenceWeight) || referenceWeight <= 0)
        {
            throw new ArgumentException("The selected source must have a valid quantity in the source unit.");
        }
        var result = source.Scale(weight / referenceWeight);
        if (!double.IsFinite(result.Kcal!.Value) || !double.IsFinite(result.Protein!.Value) || !double.IsFinite(result.Carbs!.Value) ||
            !double.IsFinite(result.Fat!.Value) || result.Fiber is double fibre && !double.IsFinite(fibre))
        {
            throw new ArgumentException("The weight produces nutrition values outside the supported range.");
        }
        return Fields(result);
    }
}
