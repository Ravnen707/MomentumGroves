namespace MomentumGroves.Models;

/// <summary>
/// Represents a serving's current nutrition for one fixed-weight portion.
/// </summary>
public sealed record ServingNutrition(
    string Name,
    double Weight,
    double Kcal,
    double Protein,
    double Carbs,
    double Fat,
    double? Fiber,
    string Unit = "g");
