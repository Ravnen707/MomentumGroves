using MomentumGroves.Mobile.Data;
using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.ViewModels;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

/// <summary>Collects one diary ingredient without access to a food library writer.</summary>
public class ManualMealPage : ContentPage
{
    private readonly Entry _name = Field("Item name");
    private readonly Entry _quantity = Field("Quantity", Keyboard.Numeric);
    private readonly Picker _unit = new() { Title = "Unit", ItemsSource = new[] { "g", "ml", "pc" }, SelectedIndex = 0 };
    private readonly NutrientInputs _nutrition = new();
    private readonly Label _status = Text("", true);
    private readonly DateOnly _date;
    private readonly bool _drink;
    private readonly Action<MealItemViewModel> _add;
    private readonly Func<bool> _current;
    private bool _added;
    private Nutrients? _basis;
    private double _reference;
    private bool _scaling;

    /// <summary>Creates a one-off food or drink for the calling meal.</summary>
    /// <param name="date">The selected diary date.</param>
    /// <param name="drink">Whether to enter nutrition per 100 ml.</param>
    /// <param name="current">Checks the account and registration state before adding.</param>
    /// <param name="add">Appends the reviewed card to the unsaved meal.</param>
    public ManualMealPage(DateOnly date, bool drink, Func<bool> current, Action<MealItemViewModel> add)
    {
        _date = date;
        _drink = drink;
        _current = current;
        _add = add;
        Title = drink ? "Add one-off drink" : "Add one-off food";
        _name.MaxLength = 200;
        _quantity.Text = "100";
        _quantity.Unfocused += FormatMeasurement;
        if (!drink)
        {
            _nutrition.Changed += CaptureTotals;
            _quantity.TextChanged += (_, _) => ScaleTotals();
        }

        _unit.SetDynamicResource(Picker.TextColorProperty, NutritionLayout.Ink);
        _status.IsVisible = false;
        var fields = new VerticalStackLayout { Padding = 12, Spacing = 12 };
        fields.Children.Add(Text("Only added to this meal. Your library stays unchanged.", true));
        fields.Children.Add(NutritionLayout.Section("Item details", NutritionLayout.Input("Name", _name),
            Text("Quantity", true), NutritionLayout.Quantity(_quantity, drink ? Text("ml") : _unit)));
        fields.Children.Add(NutritionLayout.Section(drink ? "Nutrition per 100 ml" : "Total nutrition", _nutrition));
        fields.Children.Add(_status);
        fields.Children.Add(NutritionLayout.FormActions(Action("Cancel", () => Navigation.PopAsync()),
            Action("Add to meal", AddAsync, true)));
        Content = new ScrollView { Content = fields };
    }

    /// <summary>Anchors revised totals to the quantity at which they were entered.</summary>
    private void CaptureTotals()
    {
        if (_scaling)
        {
            return;
        }

        _basis = null;
        if (TryReadNumber(_quantity, out _reference) && _reference > 0)
        {
            try
            {
                var values = NutrientValue.ResolveInput(_nutrition.Read());
                _basis = NutrientValue.IsValid(values) ? values : null;
            }
            catch (DataStoreException error)
            {
                SetStatus(_status, error.Message, "ErrorColor");
            }
        }
    }

    /// <summary>Refreshes manual food totals from the unrounded reference portion.</summary>
    private void ScaleTotals()
    {
        if (_basis == null || !TryReadNumber(_quantity, out var amount) || amount <= 0)
        {
            return;
        }

        var values = NutritionPortions.ManualTotals(_basis, amount, _reference);
        if (values == null)
        {
            SetStatus(_status, "Check the portion size.", "ErrorColor");
            _status.IsVisible = true;
            return;
        }

        _scaling = true;
        try
        {
            _nutrition.SetValues(values);
            _status.IsVisible = false;
        }
        finally
        {
            _scaling = false;
        }
    }

    /// <summary>Validates the portion and appends it once without submitting the diary.</summary>
    /// <returns>The navigation task after a successful addition.</returns>
    private async Task AddAsync()
    {
        if (_added || !_current())
        {
            return;
        }

        try
        {
            var unit = _drink ? "ml" : _unit.SelectedItem?.ToString() ?? "";
            var amount = ReadNumber(_quantity)!.Value;
            var values = _basis == null ? _nutrition.Read() : NutritionPortions.ManualTotals(_basis, amount, _reference)
                ?? throw new DataStoreException("Check the portion size.");
            var item = new MealItemViewModel(_date, _name.Text ?? "", amount, unit, values, _drink);
            _add(item);
            _added = true;
            await Navigation.PopAsync();
        }
        catch (DataStoreException error)
        {
            _status.IsVisible = true;
            SetStatus(_status, error.Message, "ErrorColor");
        }
    }
}
