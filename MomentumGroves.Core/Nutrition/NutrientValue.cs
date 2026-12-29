using MomentumGroves.Core.Models.Nutrition;

namespace MomentumGroves.Core.Nutrition;

public static class NutrientValue
{
    /// <summary>Resolves blank nutrition inputs at the write boundary without changing historical measurements.</summary>
    /// <param name="input">Parsed input fields, with null only for omitted values.</param>
    /// <returns>All five inputs with blanks set to zero. Invalid numbers remain invalid for validation.</returns>
    public static Nutrients ResolveInput(Nutrients input)
    {
        return new(input.Kcal ?? 0, input.Protein ?? 0, input.Carbs ?? 0, input.Fat ?? 0, input.Fiber ?? 0);
    }

    /// <summary>Checks the food library measurement unit and resolved nutrition.</summary>
    /// <param name="unit">The unit for the per-hundred basis.</param>
    /// <param name="values">Nutrition per hundred grams or millilitres.</param>
    /// <returns>True when the basis is supported and the nutrients are valid.</returns>
    public static bool IsValidFood(string? unit, Nutrients values)
    {
        return unit is "g" or "ml" && IsValid(values);
    }

    /// <summary>Combines known contributions in diary order and preserves unknown fibre on historical entries.</summary>
    /// <param name="portions">Nutrients in the original meal or diary order.</param>
    /// <returns>Required totals, the known fibre subtotal and whether every portion supplied fibre.</returns>
    public static (Nutrients Totals, bool CompleteFiber) Summarize(IEnumerable<Nutrients> portions)
    {
        double calories = 0, protein = 0, carbohydrates = 0, fat = 0;
        double? fiber = null;
        var completeFiber = true;
        foreach (var portion in portions)
        {
            calories += portion.Kcal.GetValueOrDefault();
            protein += portion.Protein.GetValueOrDefault();
            carbohydrates += portion.Carbs.GetValueOrDefault();
            fat += portion.Fat.GetValueOrDefault();
            if (portion.Fiber is double known && IsNonNegative(known))
            {
                fiber = fiber.HasValue ? fiber.Value + known : known;
            }
            else
            {
                completeFiber = false;
            }
        }

        return (new Nutrients(calories, protein, carbohydrates, fat, fiber), completeFiber && fiber.HasValue);
    }

    /// <summary>Checks resolved measurements, allowing historical records with unknown fibre.</summary>
    /// <param name="values">The nutrition on one measurement basis.</param>
    /// <returns>True when the stored energy, macronutrients and any known fibre are finite and nonnegative.</returns>
    public static bool IsValid(Nutrients values)
    {
        return values.Kcal is double calories && IsNonNegative(calories) &&
               values.Protein is double protein && IsNonNegative(protein) &&
               values.Carbs is double carbohydrates && IsNonNegative(carbohydrates) &&
               values.Fat is double fat && IsNonNegative(fat) &&
               (values.Fiber is null || IsNonNegative(values.Fiber.Value));
    }

    /// <summary>Converts a measured energy value without rounding an intermediate reading.</summary>
    /// <param name="kilojoules">The printed energy in kilojoules, if known.</param>
    /// <returns>The equivalent kilocalories or null for an unavailable reading.</returns>
    public static double? Kilocalories(double? kilojoules)
    {
        return kilojoules is double energy && IsNonNegative(energy) ? energy / 4.184 : null;
    }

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
