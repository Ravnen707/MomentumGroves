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
        return NutritionPrecision.Field(value);
    }

    /// <summary>Prepares nutrient fields for display without rounding the scaling factor.</summary>
    /// <param name="amounts">Values after applying the complete quantity ratio.</param>
    /// <returns>Two-decimal values with missing fields intact.</returns>
    public static Nutrients Fields(Nutrients amounts)
    {
        return NutritionPrecision.DisplayValues(amounts);
    }

    /// <summary>Checks the serving definition before resolving its source.</summary>
    /// <param name="name">The entered serving name.</param>
    /// <param name="weight">The quantity in the source unit.</param>
    /// <param name="oneSource">Whether exactly one source was selected.</param>
    /// <exception cref="ArgumentException">The definition cannot describe a serving.</exception>
    public static void Validate(string name, double weight, bool oneSource)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200 || !NutritionPortions.IsPositive(weight) || !oneSource)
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
        return Fields(Calculate(source, referenceWeight, weight));
    }

    /// <summary>Calculates a serving from a reference expressed in the same unit, without display rounding.</summary>
    /// <param name="source">Nutrition for the reference quantity.</param>
    /// <param name="referenceWeight">The quantity represented by the source.</param>
    /// <param name="weight">The desired serving quantity in the source unit.</param>
    /// <returns>Unrounded nutrition with unknown fibre preserved.</returns>
    /// <exception cref="ArgumentException">A quantity or nutrient is invalid or missing.</exception>
    public static Nutrients Calculate(Nutrients source, double referenceWeight, double weight)
    {
        var result = NutritionPortions.FromBasis(source, weight, referenceWeight);
        if (!NutrientValue.IsValid(source) || !NutrientValue.IsValid(result))
        {
            throw new ArgumentException("The weight produces nutrition values outside the supported range.");
        }
        return result;
    }
}
