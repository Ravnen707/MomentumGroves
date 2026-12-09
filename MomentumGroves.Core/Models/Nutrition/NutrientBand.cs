namespace MomentumGroves.Core.Models.Nutrition;

public sealed record NutrientBand(
    string Name,
    double? Actual,
    double? Target,
    double? Low,
    double? Good,
    double? High,
    string? Assessment);