using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.ViewModels;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

/// <summary>Displays a recipe ingredient with editable quantity and optional manual totals.</summary>
public class RecipeIngredientCard : ContentView
{
    private readonly RecipeIngredient _item;
    private readonly Entry _amount = Field("Quantity", Keyboard.Numeric);
    private readonly Entry _name = Field("Ingredient name");
    private readonly Picker _unit = new() { ItemsSource = new[] { "g", "ml", "pc" } };
    private readonly MealSummary _summary;
    private readonly NutrientInputs? _inputs;

    /// <summary>Recalculates the recipe when a quantity or manual field changes.</summary>
    public event Action? Changed;

    /// <summary>Requests removal of this ingredient from the draft.</summary>
    public event Action? Removed;

    /// <summary>Keeps linked food nutrition fixed while allowing manual ingredients to be edited.</summary>
    /// <param name="item">The original ingredient, measured per hundred units.</param>
    public RecipeIngredientCard(RecipeIngredient item)
    {
        _item = item;
        _name.Text = item.Name;
        _unit.SelectedItem = item.Unit;
        _unit.SetDynamicResource(Picker.TextColorProperty, NutritionLayout.Ink);
        SetMeasurement(_amount, item.Amount);
        var manual = item.FoodId == null && item.LocalFoodId == null;
        View title = manual ? NutritionLayout.Input("Ingredient name", _name) : NutritionLayout.Heading(item.Name);
        var header = NutritionLayout.Row(title, Action("Remove", RemoveAsync, destructive: true));
        header.ColumnDefinitions[1].Width = GridLength.Auto;
        _summary = new MealSummary(NutritionLayout.Quantity(_amount, manual ? _unit : Text(item.Unit)));
        if (manual)
        {
            _inputs = new NutrientInputs(OriginalTotals(item));
            _inputs.Changed += Refresh;
            _name.TextChanged += (_, _) => Refresh();
            _unit.SelectedIndexChanged += (_, _) => Refresh();
        }

        Content = _inputs == null ? NutritionLayout.Section(header, _summary) :
            NutritionLayout.Section(header, Text("Nutrition for this quantity", true), _inputs, _summary);
        Refresh();
        _amount.Unfocused += FormatMeasurement;
        _amount.TextChanged += (_, _) => Refresh();
    }

    /// <summary>Scales the original manual values while leaving omitted nutrients blank.</summary>
    /// <param name="item">The per-hundred measurements and original quantity.</param>
    /// <returns>The exact editable totals.</returns>
    private static Nutrients OriginalTotals(RecipeIngredient item)
    {
        return new Nutrients(NutritionPortions.Scale(item.Kcal, item.Amount, 100),
            NutritionPortions.Scale(item.Protein, item.Amount, 100),
            NutritionPortions.Scale(item.Carbs, item.Amount, 100),
            NutritionPortions.Scale(item.Fat, item.Amount, 100),
            NutritionPortions.Scale(item.Fiber, item.Amount, 100));
    }

    /// <summary>Signals removal without changing the saved food.</summary>
    /// <returns>A completed interaction task.</returns>
    private Task RemoveAsync()
    {
        Removed?.Invoke();
        return Task.CompletedTask;
    }

    /// <summary>Reads exact quantities and converts manual totals through the shared editor rules.</summary>
    /// <returns>The ingredient for the current recipe draft.</returns>
    /// <exception cref="DataStoreException">The quantity or nutrient input cannot be used.</exception>
    public RecipeIngredient Read()
    {
        var amount = ReadNumber(_amount)!.Value;
        if (_inputs == null)
        {
            return _item with { Amount = amount };
        }

        var values = _inputs.Read();
        return NutritionLibraryViewModel.ManualIngredient(_item, new RecipeIngredient(null, _name.Text ?? "",
            _unit.SelectedItem as string ?? "", amount, values.Kcal, values.Protein, values.Carbs, values.Fat, values.Fiber));
    }

    /// <summary>Invalidates the contribution and meal preview together during incomplete edits.</summary>
    private void Refresh()
    {
        try
        {
            _summary.Show(NutritionLibraryViewModel.Contribution(Read()));
        }
        catch (Exception error) when (error is DataStoreException or ArgumentException)
        {
            _summary.Show(null);
        }

        Changed?.Invoke();
    }
}
