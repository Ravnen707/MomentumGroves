using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Core.Nutrition;

namespace MomentumGroves.Mobile.Models;

/// <summary>One printed column before the user confirms its basis. Missing measurements remain null.</summary>
public record LabelColumn(
    bool Serving,
    double? Quantity,
    string? Unit,
    double? Kcal,
    double? Protein,
    double? Carbs,
    double? Fat,
    double? Fibre)
{
    public string? ProductName { get; init; }

    public int ValueCount => new[] { Kcal, Protein, Carbs, Fat, Fibre }.Count(value => value != null);
    public bool HasValues => ValueCount > 0;

    /// <summary>Converts one confirmed portion to the food form's basis without changing units.</summary>
    /// <param name="amount">Confirmed grams or millilitres in the portion.</param>
    /// <param name="unit">The corresponding food unit.</param>
    /// <returns>Unrounded values per hundred of the same unit.</returns>
    /// <exception cref="ArgumentException">The quantity is invalid or the confirmed unit conflicts with the label.</exception>
    public LabelColumn PerHundred(double amount, string unit)
    {
        if (!NutritionPortions.IsPositive(amount) || unit is not ("g" or "ml") || Unit != null && Unit != unit)
        {
            throw new ArgumentException("Confirm the quantity in the unit printed on the label.");
        }

        var source = new Nutrients(Kcal, Protein, Carbs, Fat, Fibre);
        var food = NutritionPortions.FromBasis(source, 100, amount);
        return this with
        {
            Serving = false, Quantity = 100, Unit = unit, Kcal = food.Kcal, Protein = food.Protein,
            Carbs = food.Carbs, Fat = food.Fat, Fibre = food.Fiber
        };
    }
}
