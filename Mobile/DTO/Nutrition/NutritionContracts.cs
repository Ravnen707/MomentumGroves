using System.Text.Json.Nodes;
using MomentumGroves.Core.Models.Nutrition;

namespace MomentumGroves.Mobile.DTO.Nutrition;

internal sealed record NutritionSettings(
    string Status,
    string Date,
    JsonObject Profile,
    NutritionTarget? Target,
    string? EffectiveDate,
    string Version,
    bool IsCached = false);

internal sealed record LibraryPage<T>(string Status, List<T> Items, long? NextAfterId, bool IsCached = false);

internal sealed record DiaryEntry(JsonObject Entry, string Version);

internal sealed record DiaryDay(
    string Status,
    string Date,
    List<DiaryEntry> Entries,
    bool SickDay,
    bool CheatDay,
    bool FiberActive,
    bool IsCached = false,
    string[]? BreakDates = null);

internal sealed record DiaryMutation(string Status, JsonObject? Entry, string? Version);

internal sealed record NutritionFood(
    long Id,
    string Name,
    string Unit,
    double Kcal,
    double Protein,
    double Carbs,
    double Fat,
    double? Fiber);

public sealed record RecipeIngredient(
    long? FoodId,
    string Name,
    string Unit,
    double Amount,
    double? Kcal,
    double? Protein,
    double? Carbs,
    double? Fat,
    double? Fiber)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? LocalFoodId { get; init; }
}

public sealed record NutritionRecipe(
    long Id,
    string Name,
    double? FinishedWeight,
    double? MealWeightInGrams,
    double? Kcal,
    double? Protein,
    double? Carbs,
    double? Fat,
    double? Fiber,
    List<RecipeIngredient>? Ingredients);

public sealed record ServingBasis(
    string Name,
    double Weight,
    double? Kcal,
    double? Protein,
    double? Carbs,
    double? Fat,
    double? Fiber,
    string Unit = "g");

public sealed record NutritionServing(
    long Id,
    string Name,
    double Weight,
    long? FoodId,
    long? RecipeId,
    string? SourceName,
    ServingBasis? Nutrition,
    string Unit = "g");

internal enum NutritionLibraryKind
{
    Foods,
    Recipes,
    Servings
}

internal sealed record NutritionChoice(long Id, string Name, string Details, object Source);

internal sealed record NutritionSearchHit(long Id, string Name, JsonObject Source);

internal sealed record NutritionDayFlags(string Status, bool SickDay, bool CheatDay);

internal sealed record PendingNutritionChange(
    Guid Id,
    string Rpc,
    string Resource,
    string Date,
    string Label,
    JsonObject Arguments,
    string State = "Pending");
