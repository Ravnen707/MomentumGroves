namespace MomentumGroves.Models;

/// <summary>
/// Specifies the amount and source of a recipe ingredient. Source nutrition is expressed per 100 units.
/// </summary>
public sealed record RecipeIngredientInput(
    long? FoodId,
    double Amount,
    SaveLibraryFood? ManualFood = null);
