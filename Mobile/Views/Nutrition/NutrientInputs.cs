using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Mobile.Data;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

/// <summary>Edits five optional nutrition measurements without rounding untouched values.</summary>
public class NutrientInputs : VerticalStackLayout
{
    private readonly Entry[] _fields =
    [
        Field("Calories", Keyboard.Numeric), Field("Protein", Keyboard.Numeric),
        Field("Carbohydrates", Keyboard.Numeric), Field("Fat", Keyboard.Numeric), Field("Fibre", Keyboard.Numeric)
    ];

    /// <summary>Notifies the containing form when a nutrient changes.</summary>
    public event Action? Changed;

    /// <summary>Builds labelled inputs with optional original measurements.</summary>
    /// <param name="basis">The initial values in the basis displayed by the caller.</param>
    public NutrientInputs(Nutrients? basis = null)
    {
        Spacing = 8;
        SetValues(basis);
        foreach (var field in _fields)
        {
            field.Unfocused += FormatMeasurement;
            field.TextChanged += (_, _) => Changed?.Invoke();
        }

        Children.Add(NutritionLayout.Input("Calories", _fields[0], "kcal"));
        Children.Add(NutritionLayout.Row(NutritionLayout.Input("Protein", _fields[1], "g"),
            NutritionLayout.Input("Carbohydrates", _fields[2], "g")));
        Children.Add(NutritionLayout.Row(NutritionLayout.Input("Fat", _fields[3], "g"),
            NutritionLayout.Input("Fibre", _fields[4], "g")));
    }

    /// <summary>Indicates whether replacing the current nutrition would discard any input.</summary>
    public bool Empty => _fields.All(input => string.IsNullOrWhiteSpace(input.Text));

    /// <summary>Loads the exact original values when scanning, resetting or editing a product.</summary>
    /// <param name="basis">The provider measurements, or null to clear all fields.</param>
    public void SetValues(Nutrients? basis)
    {
        double?[] values = [basis?.Kcal, basis?.Protein, basis?.Carbs, basis?.Fat, basis?.Fiber];
        for (var index = 0; index < _fields.Length; index++)
        {
            SetMeasurement(_fields[index], values[index]);
        }
    }

    /// <summary>Reads the current fields with blanks retained for domain validation.</summary>
    /// <returns>The unrounded input values.</returns>
    /// <exception cref="DataStoreException">A nonempty field is not a finite number.</exception>
    public Nutrients Read()
    {
        return new Nutrients(ReadNumber(_fields[0], true), ReadNumber(_fields[1], true),
            ReadNumber(_fields[2], true), ReadNumber(_fields[3], true), ReadNumber(_fields[4], true));
    }
}