namespace MomentumGroves.Core.Nutrition;

public static class NutrientValue
{
    /// <summary>
    /// Determines whether a known nutrition amount can be accepted as nonnegative input.
    /// </summary>
    /// <param name="value">The amount to validate.</param>
    /// <returns>True when the amount is finite and nonnegative.</returns>
    public static bool IsNonNegative(double value)
    {
        return double.IsFinite(value) && value >= 0;
    }
}
