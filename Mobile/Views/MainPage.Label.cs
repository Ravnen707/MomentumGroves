using System.Globalization;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.Models;

namespace MomentumGroves.Mobile.Views;

public partial class MainPage
{
    private bool _createServing;
    private bool _portionValues;
    private LabelColumn? _printedPortion;

    /// <summary>Ends a scan continuation without clearing the food draft.</summary>
    private void ResetServingIntent()
    {
        _createServing = false;
        _portionValues = false;
        _printedPortion = null;
        ExistingFoodButton.IsVisible = false;
        ServingInput.IsVisible = ServingLabel.IsVisible = NormalizedPreview.IsVisible = false;
        ServingInput.Text = "";
        BasisLabel.Text = "Nutrition per";
        UnitInput.Items[0] = "100 g";
        UnitInput.Items[1] = "100 ml";
    }

    /// <summary>Resolves the printed basis before replacing any existing form values.</summary>
    /// <param name="columns">One or two independently read columns.</param>
    /// <param name="account">The requesting account revision.</param>
    /// <param name="visit">The form visit after camera dismissal.</param>
    /// <returns>The review and form update task.</returns>
    private async Task ReviewLabelAsync(List<LabelColumn> columns, int account, int visit)
    {
        var (column, portion) = await ChooseColumnAsync(columns);
        if (!CurrentDraft(account, visit))
        {
            return;
        }

        if (portion != null && column == null && columns.Count == 2)
        {
            if (Window?.Page is HomePage home)
            {
                await home.OpenScannedServingAsync(this, portion);
            }

            return;
        }

        if (column == null && portion != null)
        {
            column = portion.Unit == null ? await ResolveUnitAsync(portion) : portion;
        }

        if (column == null || !CurrentDraft(account, visit) ||
            !await ConfirmReplacementAsync(column.ProductName != null) || !CurrentDraft(account, visit))
        {
            return;
        }

        ApplyScan(column);
        if (portion != null)
        {
            ConfigurePortion(column, portion);
        }
    }

    /// <summary>Requests a unit only when the serving heading did not identify one.</summary>
    /// <param name="portion">The printed portion values.</param>
    /// <returns>The same values with a confirmed unit or null on cancellation.</returns>
    private async Task<LabelColumn?> ResolveUnitAsync(LabelColumn portion)
    {
        var unit = await DisplayActionSheet("Serving unit", "Cancel", null, "g", "ml");
        return unit is "g" or "ml" ? portion with { Unit = unit } : null;
    }

    /// <summary>Keeps the printed quantity editable before conversion or creation of a linked serving.</summary>
    /// <param name="column">Values used to create the food.</param>
    /// <param name="portion">The printed serving heading.</param>
    private void ConfigurePortion(LabelColumn column, LabelColumn portion)
    {
        _createServing = true;
        _portionValues = column.Serving;
        if (_portionValues)
        {
            _printedPortion = column;
            BasisLabel.Text = "Nutrition per serving · unit";
            UnitInput.Items[0] = "g";
            UnitInput.Items[1] = "ml";
            UnitInput.SelectedIndex = column.Unit == "ml" ? 1 : 0;
        }

        ExistingFoodButton.IsVisible = _portionValues;
        ServingInput.IsVisible = ServingLabel.IsVisible = true;
        ServingInput.Text = portion.Unit == column.Unit ? FormatField(portion.Quantity) : "";
        FormStatus.Text = _portionValues
            ? "Check the printed serving values. Save the food per 100 first, then review and save its serving."
            : "Check the per-100 values. Save the food first, then review and save its serving.";
        UpdatePortionPreview();
    }

    /// <summary>Uses the chosen source's own nutrition when the product already exists.</summary>
    /// <param name="sender">Existing food action.</param>
    /// <param name="args">Tap notification.</param>
    private async void ExistingFoodClicked(object? sender, EventArgs args)
    {
        if (!_portionValues || !CurrentDraft(_accountRevision, _visit) || Window?.Page is not HomePage home)
        {
            return;
        }

        var unit = UnitInput.SelectedIndex == 1 ? "ml" : "g";
        var amount = TryNumber(ServingInput.Text, out var value) ? value : (double?)null;
        var portion = new LabelColumn(true, amount, unit, null, null, null, null, null)
            { ProductName = NameInput.Text };
        try
        {
            await home.OpenScannedServingAsync(this, portion, (_, _) => ClearForm());
        }
        catch (Exception)
        {
            await DisplayAlert("Serving unavailable", "Try opening the serving again.", "OK");
        }
    }

    /// <summary>Shows the food values that will be saved after editing a portion-only scan.</summary>
    private void UpdatePortionPreview()
    {
        if (!_createServing)
        {
            return;
        }

        var unit = UnitInput.SelectedIndex == 1 ? "ml" : "g";
        ServingLabel.Text = $"Serving quantity ({unit}) *";
        NormalizedPreview.IsVisible = _portionValues;
        if (!_portionValues || !TryNumber(ServingInput.Text, out var quantity) || quantity <= 0)
        {
            NormalizedPreview.Text = "";
            return;
        }

        var food = NormalizedFood(quantity, unit);
        NormalizedPreview.Text = $"Per 100 {unit} · {Describe(food)}";
    }

    /// <summary>Scales the reviewed fields once, leaving incomplete measurements unknown.</summary>
    /// <param name="quantity">Positive quantity in the selected unit.</param>
    /// <param name="unit">The selected physical unit.</param>
    /// <returns>The exact food fields used for preview and saving.</returns>
    private LabelColumn NormalizedFood(double quantity, string unit)
    {
        var original = _printedPortion;
        return new LabelColumn(true, quantity, unit, Reviewed(KcalInput, original?.Kcal),
            Reviewed(ProteinInput, original?.Protein), Reviewed(CarbsInput, original?.Carbs),
            Reviewed(FatInput, original?.Fat), Reviewed(FiberInput, original?.Fibre)).PerHundred(quantity, unit);
    }

    /// <summary>Avoids rounding a kJ conversion or milligram amount twice before normalization.</summary>
    /// <param name="input">The user's reviewed field.</param>
    /// <param name="original">The original reading before display rounding.</param>
    /// <returns>The edited value or the original measurement when unchanged.</returns>
    private static double? Reviewed(Entry input, double? original)
    {
        if (original != null && input.Text == FormatField(original))
        {
            return original;
        }

        return TryNumber(input.Text, out var amount) ? amount : null;
    }

    /// <summary>Summarizes scanned or normalized amounts without replacing missing fields with zero.</summary>
    /// <param name="column">One measured basis.</param>
    /// <returns>Human-readable amounts for review.</returns>
    private static string Describe(LabelColumn column)
    {
        return $"{column.Kcal?.ToString("0.##") ?? "?"} kcal · Protein {column.Protein?.ToString("0.##") ?? "?"} g · " +
               $"Carbs {column.Carbs?.ToString("0.##") ?? "?"} g · Fat {column.Fat?.ToString("0.##") ?? "?"} g · " +
               $"Fibre {column.Fibre?.ToString("0.##") ?? "?"} g";
    }

    /// <summary>Selects a single source of nutrient values without merging manufacturer rounding differences.</summary>
    /// <param name="columns">The printed columns in visual order.</param>
    /// <returns>Standard values and optional portion, or two nulls on cancellation.</returns>
    private async Task<(LabelColumn? Food, LabelColumn? Portion)> ChooseColumnAsync(List<LabelColumn> columns)
    {
        if (columns.Count == 1)
        {
            var only = columns[0];
            var basis = only.Serving || only.Unit != null ? only : await ResolveBasisAsync(only);
            return basis?.Serving == true ? (null, basis) : (basis, null);
        }

        var standard = columns.Single(column => !column.Serving);
        var serving = columns.Single(column => column.Serving);
        var amount = serving.Quantity is > 0 ? $"{serving.Quantity:0.##} {serving.Unit}" : "quantity needed";
        var title =
            $"Per 100 {standard.Unit} · Serving {amount}\n{standard.ProductName}\nPer 100 · {Describe(standard)}";
        if (serving.HasValues)
        {
            title += $"\nServing · {Describe(serving)}";
        }

        const string food = "Create food or drink";
        const string existing = "Create serving (select existing food)";
        const string both = "Create both";
        var options = serving.Unit != null && serving.Unit != standard.Unit
            ? new[] { food, existing }
            : new[] { food, existing, both };
        var choice = await DisplayActionSheet(title.Trim(), "Cancel", null, options);
        return (choice == food || choice == both ? standard : null,
            choice == existing || choice == both ? serving : null);
    }

    /// <summary>Requires a manual basis for a single column without a readable heading.</summary>
    /// <param name="column">Values without a reliable measurement basis.</param>
    /// <returns>The manually identified column or null on cancellation.</returns>
    private async Task<LabelColumn?> ResolveBasisAsync(LabelColumn column)
    {
        var choice = await DisplayActionSheet("Confirm the printed basis", "Cancel", null, "Per 100 g", "Per 100 ml",
            "Per serving");
        return choice switch
        {
            "Per 100 g" => column with { Unit = "g", Quantity = 100 },
            "Per 100 ml" => column with { Unit = "ml", Quantity = 100 },
            "Per serving" => column with { Serving = true },
            _ => null
        };
    }

    /// <summary>Formats nutrition and quantities at the shared input precision.</summary>
    /// <param name="value">Recognized value, if available.</param>
    /// <returns>Editable text or an empty field.</returns>
    private static string FormatField(double? value)
    {
        return ServingRules.Field(value)?.ToString("0.##", CultureInfo.InvariantCulture) ?? "";
    }

    /// <summary>Protects retained manual input before a successful scan replaces the nutrition fields.</summary>
    /// <param name="replaceName">Whether the barcode lookup also replaces the product name.</param>
    /// <returns>Whether the new data may replace the draft.</returns>
    private async Task<bool> ConfirmReplacementAsync(bool replaceName)
    {
        Entry[] fields = [KcalInput, ProteinInput, CarbsInput, FatInput, FiberInput];
        if (!fields.Any(field => !string.IsNullOrWhiteSpace(field.Text)) &&
            (!replaceName || string.IsNullOrWhiteSpace(NameInput.Text)))
        {
            return true;
        }

        var target = replaceName ? "name, unit and nutrition values" : "unit and nutrition values";
        return await DisplayAlert("Replace draft?", $"Replace the {target}? Unread values will be left blank.",
            "Replace", "Keep draft");
    }

    /// <summary>Populates the existing food inputs without saving or inferring missing values.</summary>
    /// <param name="column">Reviewed values per 100 g or 100 ml.</param>
    private void ApplyScan(LabelColumn column)
    {
        ResetServingIntent();
        if (column.ProductName != null)
        {
            NameInput.Text = column.ProductName;
        }

        UnitInput.SelectedIndex = column.Unit == "ml" ? 1 : 0;
        KcalInput.Text = FormatField(column.Kcal);
        ProteinInput.Text = FormatField(column.Protein);
        CarbsInput.Text = FormatField(column.Carbs);
        FatInput.Text = FormatField(column.Fat);
        FiberInput.Text = FormatField(column.Fibre);
        FormStatus.Text =
            "Check the unit and every value before saving. Complete missing fields and leave unknown fibre blank.";
        FormStatus.IsVisible = true;
    }
}