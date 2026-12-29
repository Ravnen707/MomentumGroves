using MomentumGroves.Core.Models.Nutrition;

namespace MomentumGroves.Core.Nutrition;

/// <summary>Calculates a whole recipe from its ordered ingredient list.</summary>
public static class RecipeNutrition
{
    /// <summary>Preserves the finished-to-raw ratio for comparable custom ingredient amounts.</summary>
    /// <param name="amount">Selected portion before customization.</param>
    /// <param name="unit">Portion unit.</param>
    /// <param name="raw">Original raw portion sum.</param>
    /// <param name="parts">Adjusted ingredient quantities and units.</param>
    /// <returns>Adjusted measurement, retaining the selected portion for mixed units.</returns>
    public static double CustomAmount(double amount, string unit, double raw, IEnumerable<(double Amount, string Unit)> parts)
    {
        var sum = 0d;
        foreach (var part in parts)
        {
            if (part.Unit != unit)
            {
                return amount;
            }

            sum += part.Amount;
        }

        return sum * (amount / raw);
    }

    /// <summary>Resolves the recipe basis without combining quantities in different units.</summary>
    /// <param name="ingredients">The quantity and unit of every ingredient.</param>
    /// <param name="finishedGrams">The explicitly measured finished weight, if supplied.</param>
    /// <returns>The measured basis, one whole mixed recipe, or null for an invalid measurement.</returns>
    public static (double Size, string Unit)? Measurement(IEnumerable<(double Amount, string Unit)> ingredients,
        double? finishedGrams)
    {
        string? commonUnit = null;
        var total = 0d;
        foreach (var ingredient in ingredients)
        {
            if (!NutritionPortions.IsPositive(ingredient.Amount) || ingredient.Unit is not ("g" or "ml" or "pc"))
            {
                return null;
            }

            commonUnit ??= ingredient.Unit;
            if (commonUnit != ingredient.Unit)
            {
                commonUnit = "pc";
            }

            if (commonUnit != "pc")
            {
                total += ingredient.Amount;
            }
        }

        if (commonUnit is null)
        {
            return null;
        }

        if (finishedGrams is double weight)
        {
            return NutritionPortions.IsPositive(weight) ? (weight, "g") : null;
        }

        if (commonUnit == "pc")
        {
            return (1, "pc");
        }

        return NutritionPortions.IsPositive(total) ? (total, commonUnit) : null;
    }

    /// <summary>Combines the known contributions of each nutrient without rounding individual ingredients.</summary>
    /// <param name="ingredients">Measured quantities and nutrition per hundred units in recipe order.</param>
    /// <returns>Whole-recipe totals with unknown nutrients retained when no contribution is known.</returns>
    public static Nutrients Calculate(IEnumerable<(double Amount, Nutrients Basis)> ingredients)
    {
        var items = ingredients.ToArray();
        return new Nutrients(Total(items, value => value.Kcal), Total(items, value => value.Protein),
            Total(items, value => value.Carbs), Total(items, value => value.Fat), Total(items, value => value.Fiber));
    }

    /// <summary>Uses the diary's original order of multiplication and division for one nutrient.</summary>
    /// <param name="items">Ordered ingredient quantities and bases.</param>
    /// <param name="select">The nutrient to aggregate.</param>
    /// <returns>The unrounded sum or null when no ingredient supplies a value.</returns>
    private static double? Total((double Amount, Nutrients Basis)[] items, Func<Nutrients, double?> select)
    {
        double? total = null;
        foreach (var item in items)
        {
            if (select(item.Basis) is double value)
            {
                var contribution = NutritionPortions.ScaleContribution(value, item.Amount, 100);
                total = total.HasValue ? total.Value + contribution : contribution;
            }
        }

        return total;
    }

    /// <summary>Validates a recipe header and its distinct saved food references before persistence.</summary>
    /// <param name="name">The submitted recipe name.</param>
    /// <param name="finishedWeight">Optional measured weight in grams.</param>
    /// <param name="foodIds">One identifier per ingredient, with null for manual ingredients.</param>
    /// <exception cref="ArgumentException">The header or ingredient selection is invalid.</exception>
    public static void Validate(string? name, double? finishedWeight, IEnumerable<long?> foodIds)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200 ||
            finishedWeight is double weight && !NutritionPortions.IsPositive(weight))
        {
            throw new ArgumentException("The recipe does not contain valid details.");
        }

        var savedFoods = new HashSet<long>();
        var hasIngredients = false;
        foreach (var foodId in foodIds)
        {
            hasIngredients = true;
            if (foodId is long identifier && (identifier <= 0 || !savedFoods.Add(identifier)))
            {
                throw new ArgumentException("The recipe does not contain valid details.");
            }
        }

        if (!hasIngredients)
        {
            throw new ArgumentException("The recipe does not contain valid details.");
        }
    }
}
