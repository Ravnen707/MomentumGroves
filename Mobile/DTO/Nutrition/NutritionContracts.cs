using System.Text.Json.Nodes;

namespace MomentumGroves.Mobile.DTO.Nutrition;

internal sealed record NutritionProfile(double Weight, double TargetWeight, double Height, int Age, string Sex,
    bool IncludeBmi, bool IncludeTraining, int TrainingDays, double Deficit, double? BodyFatPercent, double ProteinFactor, double FatPercent);

internal sealed record Nutrients(double? Kcal, double? Protein, double? Carbs, double? Fat, double? Fiber);

internal sealed record NutritionTarget(NutritionProfile Profile, Nutrients Goals);

internal sealed record NutritionSettings(string Status, string Date, JsonObject Profile, NutritionTarget? Target, string? EffectiveDate, string Version, bool IsCached = false);

internal sealed record NutritionCalculation(NutritionTarget Target, double Bmr, double Maintenance, double? WeeklyLoss,
    double? Bmi, string? BmiCategory, IReadOnlyList<double> MacroShares);

internal sealed record NutrientBand(string Name, double? Actual, double? Target, double? Low, double? Good, double? High, string? Assessment);

internal sealed record LibraryPage<T>(string Status, List<T> Items, long? NextAfterId);

internal sealed record DiaryEntry(JsonObject Entry, string Version);

internal sealed record DiaryDay(string Status, string Date, List<DiaryEntry> Entries, bool SickDay, bool CheatDay, bool FiberActive, bool IsCached = false);

internal sealed record DiaryMutation(string Status, JsonObject? Entry, string? Version);

internal sealed record NutritionFood(long Id, string Name, string Unit, double Kcal, double Protein, double Carbs, double Fat, double? Fiber);

internal sealed record RecipeIngredient(long? FoodId, string Name, string Unit, double Amount, double? Kcal, double? Protein,
    double? Carbs, double? Fat, double? Fiber);

internal sealed record NutritionRecipe(long Id, string Name, double? FinishedWeight, double? MealWeightInGrams,
    double? Kcal, double? Protein, double? Carbs, double? Fat, double? Fiber, List<RecipeIngredient>? Ingredients);

internal sealed record ServingBasis(string Name, double Weight, double? Kcal, double? Protein, double? Carbs, double? Fat, double? Fiber);

internal sealed record NutritionServing(long Id, string Name, double Weight, long? FoodId, long? RecipeId, string? SourceName, ServingBasis? Nutrition);

internal enum NutritionLibraryKind { Foods, Recipes, Servings }

internal sealed record NutritionChoice(long Id, string Name, string Details, object Source);

internal sealed record NutritionSearchHit(long Id, string Name, JsonObject Source);

internal sealed record NutritionDayFlags(string Status, bool SickDay, bool CheatDay);

internal sealed record PendingNutritionChange(Guid Id, string Rpc, string Resource, string Date, string Label,
    JsonObject Arguments, string State = "Pending");
