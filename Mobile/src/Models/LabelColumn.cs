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
    /// <returns>Values per hundred of the same unit.</returns>
    public LabelColumn PerHundred(double amount, string unit)
    {
        var source = new Nutrients(Kcal, Protein, Carbs, Fat, Fibre);
        var food = ServingRules.Fields(source.Scale(100d / amount));
        return this with
        {
            Serving = false, Quantity = 100, Unit = unit, Kcal = food.Kcal, Protein = food.Protein,
            Carbs = food.Carbs, Fat = food.Fat, Fibre = food.Fiber
        };
    }
}
