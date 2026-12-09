namespace MomentumGroves.Core.Models.Nutrition;

public sealed record NutritionProfile(
    double Weight,
    double TargetWeight,
    double Height,
    int Age,
    string Sex,
    bool IncludeBmi,
    bool IncludeTraining,
    int TrainingDays,
    double Deficit,
    double? BodyFatPercent,
    double ProteinFactor,
    double FatPercent);