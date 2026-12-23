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
    public bool HasValues => Kcal != null || Protein != null || Carbs != null || Fat != null || Fibre != null;

    /// <summary>Converts one confirmed portion to the food form's basis without changing units.</summary>
    /// <param name="amount">Confirmed grams or millilitres in the portion.</param>
    /// <param name="unit">The corresponding food unit.</param>
    /// <returns>Values per hundred of the same unit.</returns>
    public LabelColumn PerHundred(double amount, string unit)
    {
        var factor = 100d / amount;
        return new LabelColumn(false, 100, unit, Kcal * factor, Protein * factor, Carbs * factor, Fat * factor,
            Fibre * factor);
    }
}