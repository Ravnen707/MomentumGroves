using System.Globalization;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.ViewModels;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

/// <summary>Displays a removable library or one-off item with quantity and meal-local nutrition inputs.</summary>
public class MealItemCard : VerticalStackLayout
{
    private readonly MealItemViewModel _item;
    private readonly Action _changed;
    private readonly Entry _quantity = Field("Quantity", Keyboard.Numeric);
    private readonly Label _error = Text("", true);
    private readonly MealSummary _summary;
    private readonly NutrientInputs _fields;
    private readonly List<Entry> _parts = [];
    private readonly Label _adjusted = Text("", true);

    /// <summary>Requests removal of this card only.</summary>
    public event Action? Removed;

    /// <summary>Builds a portion editor whose changes affect only this card.</summary>
    /// <param name="item">The independent meal item.</param>
    /// <param name="changed">Refreshes the combined meal after editing.</param>
    public MealItemCard(MealItemViewModel item, Action changed)
    {
        _item = item;
        _changed = changed;
        Spacing = 6;
        _fields = new NutrientInputs(item.Basis);
        _summary = new MealSummary(NutritionLayout.Quantity(_quantity, UnitControl()));
        _summary.Show(DiaryPortions.ReadNutrients(item.Portion!));
        _quantity.Text = item.InitialAmount.ToString("R", CultureInfo.CurrentCulture);
        SemanticProperties.SetDescription(_quantity, $"{item.Name} quantity");
        Children.Add(CreateHeader());
        Children.Add(_summary);
        var standard = AddEditor();
        if (item.Kind == "Recipe")
        {
            AddCustomization(standard);
        }

        Children.Add(_error);
        _quantity.TextChanged += (_, _) => Refresh();
        _error.IsVisible = false;
    }

    /// <summary>Pairs the source identity with its own removal action.</summary>
    /// <returns>The card heading and accessible remove button.</returns>
    private Grid CreateHeader()
    {
        var remove = Action("Remove", () =>
        {
            Removed?.Invoke();
            return Task.CompletedTask;
        }, destructive: true);
        SemanticProperties.SetDescription(remove, $"Remove {_item.Name}");
        var title = new VerticalStackLayout
        {
            Children = { NutritionLayout.Heading(_item.Name), Text(_item.Kind, true) }
        };
        var header = NutritionLayout.Row(title, remove);
        header.ColumnDefinitions[1].Width = GridLength.Auto;
        return header;
    }

    /// <summary>Offers only compatible units and retains invalid input when conversion fails.</summary>
    /// <returns>The unit picker or a fixed label for servings and unmeasured recipes.</returns>
    private View UnitControl()
    {
        if (!_item.CanConvert)
        {
            return Text(_item.Kind == "Serving" ? "Servings" : _item.Unit);
        }

        var picker = new Picker
        {
            Title = "Unit", ItemsSource = new[] { _item.Measurement, "pc" }, SelectedIndex = 0
        };
        picker.SelectedIndexChanged += (_, _) => ChangeUnit(picker);
        return picker;
    }

    /// <summary>Converts the quantity or restores the previous unit when the input is invalid.</summary>
    /// <param name="picker">The unit selector for this card.</param>
    private void ChangeUnit(Picker picker)
    {
        if (picker.SelectedItem is not string unit || unit == _item.Unit)
        {
            return;
        }

        try
        {
            var converted = _item.SwitchUnit(ReadNumber(_quantity)!.Value);
            var text = converted.ToString("R", CultureInfo.CurrentCulture);
            if (_quantity.Text == text)
            {
                Refresh();
                return;
            }

            _quantity.Text = text;
        }
        catch (DataStoreException error)
        {
            picker.SelectedItem = _item.Unit;
            ShowError(error.Message);
        }
    }

    /// <summary>Edits the source basis locally so future quantity changes scale the corrected values.</summary>
    /// <returns>The standard nutrition controls.</returns>
    private View AddEditor()
    {
        _fields.Changed += Refresh;
        var heading = _item.Kind switch
        {
            "Serving" => "Nutrition per serving",
            "Recipe" => "Nutrition for whole recipe",
            _ when _item.ManualTotals => $"Nutrition for {_item.InitialAmount} {_item.Unit}",
            _ => $"Nutrition per 100 {_item.Measurement}"
        };
        var editor = NutritionLayout.Section(heading, _fields);
        editor.IsVisible = false;
        var toggle = new Button { Text = "Edit nutrition", CornerRadius = 11, MinimumHeightRequest = 48 };
        NutritionLayout.StyleAction(toggle);
        toggle.Clicked += (_, _) =>
        {
            editor.IsVisible = !editor.IsVisible;
            toggle.Text = editor.IsVisible ? "Hide nutrition editor" : "Edit nutrition";
        };
        var standard = new VerticalStackLayout { Spacing = 6, Children = { toggle, editor } };
        Children.Add(standard);
        return standard;
    }

    /// <summary>Offers per-ingredient customization for this intake only.</summary>
    /// <param name="standard">Whole-recipe nutrition controls.</param>
    private void AddCustomization(View standard)
    {
        var fields = new VerticalStackLayout { Spacing = 6 };
        var toggle = new Button { Text = "Adjust ingredients" };
        NutritionLayout.StyleAction(toggle);
        toggle.Clicked += (_, _) =>
        {
            if (_parts.Count == 0)
            {
                if (_item.Portion == null)
                {
                    ShowError("Check the portion before adjusting ingredients.");
                    return;
                }

                foreach (var part in _item.Ingredients(ReadNumber(_quantity)!.Value))
                {
                    var input = Field("Quantity", Keyboard.Numeric);
                    input.Text = part.Amount.ToString("R", CultureInfo.CurrentCulture);
                    _parts.Add(input);
                    fields.Children.Add(NutritionLayout.Input(part.Name, input, part.Unit));
                    input.TextChanged += (_, _) => Refresh();
                }
            }
            else
            {
                _parts.Clear();
                fields.Children.Clear();
            }

            standard.IsVisible = _summary.IsEnabled = _parts.Count == 0;
            toggle.Text = _parts.Count == 0 ? "Adjust ingredients" : "Use standard portion";
            Refresh();
        };
        Children.Add(toggle);
        Children.Add(fields);
        _adjusted.IsVisible = false;
        Children.Add(_adjusted);
    }

    /// <summary>Shows validation feedback only while the card has an error.</summary>
    /// <param name="message">The validation message, or an empty string after correction.</param>
    private void ShowError(string message)
    {
        SetStatus(_error, message, "ErrorColor");
        _error.IsVisible = message.Length > 0;
    }

    /// <summary>Updates the item and combined summary together, clearing invalid contributions.</summary>
    private void Refresh()
    {
        try
        {
            var amount = ReadNumber(_quantity)!.Value;
            if (_parts.Count > 0)
            {
                _item.Customize(amount, _parts.Select(input => ReadNumber(input)!.Value).ToArray());
            }
            else
            {
                var basis = _fields.Read();
                _item.Update(amount, basis == _item.Basis ? null : basis);
            }

            _adjusted.IsVisible = _parts.Count > 0;
            if (_adjusted.IsVisible)
            {
                _adjusted.Text = $"Adjusted portion {DiaryPortions.Number(_item.Portion!["grams"]):0.###} {_item.Unit}";
            }

            _summary.Show(DiaryPortions.ReadNutrients(_item.Portion!));
            ShowError("");
        }
        catch (DataStoreException error)
        {
            _adjusted.IsVisible = false;
            _item.Invalidate();
            _summary.Show(null);
            ShowError(error.Message);
        }

        _changed();
    }
}
