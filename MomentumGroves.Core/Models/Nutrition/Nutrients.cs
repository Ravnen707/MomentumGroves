namespace MomentumGroves.Core.Models.Nutrition;

public sealed record Nutrients(double? Kcal, double? Protein, double? Carbs, double? Fat, double? Fiber)
{
    /// <summary>
    /// Scales known nutrient amounts to a portion and preserves unknown amounts.
    /// </summary>
    /// <param name="ratio">The portion size divided by the reference size.</param>
    /// <returns>The unrounded amounts for the portion.</returns>
    public Nutrients Scale(double ratio)
    {
        return new(Kcal * ratio, Protein * ratio, Carbs * ratio, Fat * ratio, Fiber * ratio);
    }
}
