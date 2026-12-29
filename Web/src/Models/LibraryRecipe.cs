using MomentumGroves.Core.Nutrition;

namespace MomentumGroves.Models;

/// <summary>
/// Represents a recipe with total nutrition calculated from its ingredients.
/// </summary>
public sealed record LibraryRecipe(
    long Id,
    string Name,
    double? FinishedWeight,
    List<RecipeIngredientDetail> Ingredients,
    double? Kcal,
    double? Protein,
    double? Carbs,
    double? Fat,
    double? Fiber,
    DateTimeOffset CreatedUtc)
{
    private (double Size, string Unit)? Measurement { get; } = RecipeNutrition.Measurement(
        Ingredients.Select(ingredient => (ingredient.Amount, ingredient.Unit)), FinishedWeight);

    public double? MeasurementSize => Measurement?.Size;
    public string? MeasurementUnit => Measurement?.Unit;

    public double? MealWeightInGrams
    {
        get
        {
            return MeasurementUnit == "g" ? MeasurementSize : null;
        }
    }
}
