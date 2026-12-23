using MomentumGroves.Core.Models.Nutrition;

namespace MomentumGroves.Core.Nutrition;

/// <summary>Shared validation and unrounded nutrition for a fixed-weight serving.</summary>
public static class ServingRules
{
    /// <summary>Checks the serving definition before resolving its source.</summary>
    /// <param name="name">The entered serving name.</param>
    /// <param name="weight">The weight in grams.</param>
    /// <param name="oneSource">Whether exactly one source was selected.</param>
    /// <exception cref="ArgumentException">The definition cannot describe a serving.</exception>
    public static void Validate(string name, double weight, bool oneSource)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200 || !double.IsFinite(weight) || weight <= 0 || !oneSource)
        {
            throw new ArgumentException("Enter a serving name, a positive weight in grams, and one available source.");
        }
    }

    /// <summary>Calculates one serving while preserving unknown fibre.</summary>
    /// <param name="source">Nutrition for the source weight.</param>
    /// <param name="referenceWeight">Source weight in grams.</param>
    /// <param name="weight">Validated serving weight in grams.</param>
    /// <returns>Unrounded serving nutrition.</returns>
    /// <exception cref="ArgumentException">The source weight or resulting amounts are invalid.</exception>
    public static Nutrients Scale(Nutrients source, double referenceWeight, double weight)
    {
        if (!double.IsFinite(referenceWeight) || referenceWeight <= 0)
        {
            throw new ArgumentException("The selected source must have a valid weight in grams.");
        }
        var result = source.Scale(weight / referenceWeight);
        if (!double.IsFinite(result.Kcal!.Value) || !double.IsFinite(result.Protein!.Value) || !double.IsFinite(result.Carbs!.Value) ||
            !double.IsFinite(result.Fat!.Value) || result.Fiber is double fibre && !double.IsFinite(fibre))
        {
            throw new ArgumentException("The weight produces nutrition values outside the supported range.");
        }
        return result;
    }
}
