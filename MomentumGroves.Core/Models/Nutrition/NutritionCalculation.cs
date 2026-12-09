namespace MomentumGroves.Core.Models.Nutrition;

public sealed record NutritionCalculation(
    NutritionTarget Target,
    double Bmr,
    double Maintenance,
    double? WeeklyLoss,
    double? Bmi,
    string? BmiCategory,
    IReadOnlyList<double> MacroShares);