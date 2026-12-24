using System.Globalization;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.Models;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.DTO;
using MomentumGroves.Mobile.ViewModels;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

/// <summary>Reviews a food-backed serving independently of the food creation form.</summary>
public class ServingCreationPage : ContentPage
{
    private readonly ServingCreationViewModel _model;
    private readonly Entry _name = Field("Serving name");
    private readonly Label _quantity = Text("Quantity *");
    private readonly Entry _weight = Field("Serving quantity", Keyboard.Numeric);

    private readonly Picker _foods = new() { Title = "Choose food" };
    private string? _quantityUnit;

    private readonly Label _status = Text("", true);
    private readonly Label _preview = Text("", true);
    private readonly Button _save;
    private readonly Button _reload;
    private CancellationTokenSource? _load;
    private bool _saving;
    private bool _binding;
    public event EventHandler? ServingSaved;

    /// <summary>Creates the serving form with the food editor's spacing and themed controls.</summary>
    /// <param name="model">The provider-scoped serving draft.</param>
    public ServingCreationPage(ServingCreationViewModel model)
    {
        _model = model;
        Title = "Create Serving";
        SetDynamicResource(BackgroundColorProperty, "CanvasColor");
        _name.MaxLength = 200;
        _weight.TextChanged += (_, _) =>
        {
            LimitDecimals(_weight);
            UpdatePreview();
        };
        _foods.SelectedIndexChanged += (_, _) => SelectFood();
        _save = Action("Save serving", SaveAsync, true);
        _reload = Action("Reload foods", LoadAsync);
        var cancel = Action("Cancel", async () => await Navigation.PopAsync());
        var fields = new VerticalStackLayout
        {
            Spacing = 10,
            Children =
            {
                _status, Text("Serving name *"), _name, Text("Food *"), _foods, _reload,
                _quantity, _weight, _preview, _save, cancel
            }
        };
        Content = new ScrollView
            { Padding = new Thickness(16, 20), Content = NutritionLayout.Surface(fields, padding: 14) };
    }

    /// <summary>Seeds a new draft only from an acknowledged food creation.</summary>
    /// <param name="food">The saved source with its provider identity.</param>
    /// <param name="quantity">Printed or confirmed amount, if known.</param>
    public void Prefill(FoodDto food, double? quantity)
    {
        _model.Selected = food;
        _name.Text = food.Name;
        _model.ScanUnit = food.Unit;
        _weight.Text = quantity?.ToString("0.##", CultureInfo.InvariantCulture) ?? "";
    }

    /// <summary>Requires an explicit food choice for an independently scanned serving.</summary>
    /// <param name="portion">Printed serving measured in the eligible source unit.</param>
    public void PrefillScan(LabelColumn portion)
    {
        _quantityUnit = portion.Unit;
        _quantity.Text = portion.Unit == null ? "Quantity *" : $"Quantity ({portion.Unit}) *";
        _name.Text = portion.ProductName ?? "";
        _weight.Text = ServingRules.Field(portion.Quantity)?.ToString("0.##", CultureInfo.InvariantCulture) ?? "";
    }

    /// <summary>Revalidates the food list on return while retaining name and weight.</summary>
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_model.Saved)
        {
            SetStatus(_status, "Serving saved. Return to Foods.");
            return;
        }

        if (!_saving)
        {
            await LoadAsync();
        }
    }

    /// <summary>Stops obsolete reads without cancelling a dispatched save.</summary>
    protected override void OnDisappearing()
    {
        _load?.Cancel();
        base.OnDisappearing();
    }

    /// <summary>Refreshes eligible sources and exposes retry after a failed read.</summary>
    /// <returns>The current read and picker update task.</returns>
    private async Task LoadAsync()
    {
        _load?.Cancel();
        using var request = new CancellationTokenSource();
        _load = request;
        _save.IsEnabled = _foods.IsEnabled = _reload.IsVisible = false;
        SetStatus(_status, "Loading foods…");
        try
        {
            var previous = _model.Selected;
            await _model.LoadAsync(request.Token);
            request.Token.ThrowIfCancellationRequested();
            BindFoods(previous);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // The form left the active section.
        }
        catch (Exception error)
        {
            if (!request.IsCancellationRequested)
            {
                SetStatus(_status, Error(error), "ErrorColor");
                _reload.IsVisible = true;
            }
        }
        finally
        {
            if (_load == request)
            {
                _load = null;
            }
        }
    }

    /// <summary>Restores only a verified selection, without choosing an unrelated first row.</summary>
    /// <param name="previous">The requested source before the refresh.</param>
    private void BindFoods(FoodDto? previous)
    {
        _binding = true;
        _foods.ItemsSource = _model.Sources.Select(food => $"{food.Name} · {food.Unit}").ToList();
        _foods.SelectedIndex = _model.Selected == null ? -1 : _model.Sources.IndexOf(_model.Selected);
        _binding = false;
        _save.IsEnabled = _foods.IsEnabled = _model.Sources.Count > 0;
        _reload.IsVisible = !_foods.IsEnabled;
        var message = _foods.IsEnabled ? "" : "No matching foods. Create the food first.";
        if (_foods.IsEnabled && previous == null && _quantityUnit != null)
        {
            message = $"Select a matching food in {_quantityUnit}. Its saved nutrition determines the serving.";
        }

        if (previous != null && _model.Selected == null)
        {
            _weight.Text = "";
            message = "The original food is unavailable. Select another compatible food.";
        }

        SetStatus(_status, message);
        UpdatePreview();
    }

    /// <summary>Applies an explicit picker selection to the draft.</summary>
    private void SelectFood()
    {
        if (_binding)
        {
            return;
        }

        var index = _foods.SelectedIndex;
        var food = index >= 0 && index < _model.Sources.Count ? _model.Sources[index] : null;
        var previousUnit = _model.Selected?.Unit ?? _quantityUnit;
        if (previousUnit != null && food?.Unit != previousUnit)
        {
            _weight.Text = "";
        }

        _quantityUnit = food?.Unit;
        _model.Selected = food;
        SetStatus(_status, "");
        UpdatePreview();
    }

    /// <summary>Reads the same quantity for preview and saving.</summary>
    /// <returns>The quantity in the selected food unit.</returns>
    private double Quantity()
    {
        var amount = ReadNumber(_weight)!.Value;
        if (ServingRules.Field(amount) != amount)
        {
            throw new DataStoreException("Enter a quantity with up to two decimal places.");
        }

        return amount;
    }

    /// <summary>Displays derived nutrition only for a complete quantity and source.</summary>
    private void UpdatePreview()
    {
        var unit = _model.Selected?.Unit ?? _model.ScanUnit ?? _quantityUnit;
        _quantity.Text = unit == null ? "Quantity (select food for unit) *" : $"Quantity ({unit}) *";
        _preview.Text = "";
        if (_model.Selected == null || string.IsNullOrWhiteSpace(_weight.Text))
        {
            return;
        }

        try
        {
            var quantity = Quantity();
            if (quantity <= 0)
            {
                return;
            }

            var values = _model.Preview(quantity);
            var fibre = values.Fiber is double amount ? $"{amount:0.##} g" : "Unknown";
            _preview.Text =
                $"{values.Kcal:0.##} kcal · Protein {values.Protein:0.##} g · Carbs {values.Carbs:0.##} g · Fat {values.Fat:0.##} g · Fibre {fibre}";
        }
        catch (Exception error) when (error is DataStoreException or ArgumentException)
        {
            _preview.Text = error.Message;
        }
    }

    /// <summary>Guards the explicit write and returns to Foods after acknowledgement.</summary>
    /// <returns>The save and section navigation task.</returns>
    private async Task SaveAsync()
    {
        if (_saving || _model.Saved || _load != null || !_model.Current)
        {
            return;
        }

        _saving = true;
        Content.IsEnabled = false;
        NavigationPage.SetHasBackButton(this, false);
        try
        {
            await _model.SaveAsync(_name.Text ?? "", Quantity());
            if (_model.Current)
            {
                ServingSaved?.Invoke(this, EventArgs.Empty);
            }

            if (_model.Current && Window?.Page is HomePage home && home.CurrentPage == this)
            {
                await Navigation.PopToRootAsync();
            }
        }
        catch (Exception error)
        {
            var message = error is ArgumentException ? error.Message : Error(error);
            SetStatus(_status, _model.Saved ? "Serving saved. Return to Foods." : message, "ErrorColor");
            _reload.IsVisible = !_model.Saved && error is (NutritionConflictException or DataStoreException);
        }
        finally
        {
            NavigationPage.SetHasBackButton(this, true);
            Content.IsEnabled = true;
            _save.IsEnabled = !_model.Saved;
            _saving = false;
        }
    }
}
