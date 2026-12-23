using MomentumGroves.Core.Models.Nutrition;

namespace MomentumGroves.Core.Nutrition;

/// <summary>Calculates a whole recipe from its ordered ingredient list.</summary>
public static class RecipeNutrition
{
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
        return items.Any(item => select(item.Basis).HasValue)
            ? items.Sum(item => (select(item.Basis) ?? 0) * item.Amount / 100)
            : null;
    }
}
