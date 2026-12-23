using System.Globalization;
using MomentumGroves.Mobile.Models;

namespace MomentumGroves.Mobile.Views;

public partial class MainPage
{
    private bool _createServing;
    private double? _servingGrams;

    /// <summary>Ends a scan continuation without clearing the food draft.</summary>
    public void ResetServingIntent()
    {
        _createServing = false;
        _servingGrams = null;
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

        if (column == null && portion != null)
        {
            portion = await ConfirmServingAsync(portion, account, visit);
            if (portion is { Quantity: double amount, Unit: string unit })
            {
                column = portion.PerHundred(amount, unit);
            }
        }

        if (column == null || !CurrentDraft(account, visit))
        {
            return;
        }

        var volume = portion != null && (column.Unit != "g" || portion.Unit == "ml");
        if (volume && (!await ConfirmVolumeAsync(column.Unit) || !CurrentDraft(account, visit)))
        {
            return;
        }

        if (!await ConfirmReplacementAsync(false) || !CurrentDraft(account, visit))
        {
            return;
        }

        ApplyScan(column);
        _createServing = portion != null && column.Unit == "g";
        _servingGrams = portion is { Unit: "g", Quantity: > 0 } ? portion.Quantity : null;
        if (_createServing)
        {
            FormStatus.Text += " After saving, review and save the serving separately.";
        }
    }

    /// <summary>Explains the weight-only serving contract without converting volume to mass.</summary>
    /// <param name="unit">The authoritative food unit.</param>
    /// <returns>Whether the user accepts food-only creation or a separate manual weight.</returns>
    private Task<bool> ConfirmVolumeAsync(string? unit)
    {
        if (unit == "g")
        {
            return DisplayAlert("Serving weight needed",
                "Enter a measured gram weight on the serving page. Millilitres cannot be used as grams.", "Continue",
                "Cancel");
        }

        return DisplayAlert("Volume-based food",
            "Servings require a food measured in grams. Save only the food per 100 ml?", "Food only", "Cancel");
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
        var perHundred = $"Per 100 {standard.Unit}";
        var portion = serving.Quantity is > 0
            ? $"Per serving ({serving.Quantity} {serving.Unit})"
            : "Per serving (enter quantity)";
        var choice = await DisplayActionSheet("Nutrition basis", "Cancel", null, perHundred, portion, "Both");
        return (choice == perHundred || choice == "Both" ? standard : null,
            choice == portion || choice == "Both" ? serving : null);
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

    /// <summary>Confirms a portion's physical unit and amount before scaling food values.</summary>
    /// <param name="column">The serving measurements.</param>
    /// <param name="account">The requesting account revision.</param>
    /// <param name="visit">The active form visit.</param>
    /// <returns>The confirmed portion or null on cancellation.</returns>
    private async Task<LabelColumn?> ConfirmServingAsync(LabelColumn column, int account, int visit)
    {
        var unit = column.Unit ?? await DisplayActionSheet("Serving unit", "Cancel", null, "g", "ml");
        if (unit is not ("g" or "ml") || !CurrentDraft(account, visit))
        {
            return null;
        }

        var message = $"Confirm the amount in {unit} to calculate the food per 100 {unit}.";
        while (CurrentDraft(account, visit))
        {
            var input = await DisplayPromptAsync("Serving quantity", message, "Continue", "Cancel",
                keyboard: Keyboard.Numeric,
                initialValue: column.Quantity?.ToString(CultureInfo.InvariantCulture) ?? "");
            if (input == null || !CurrentDraft(account, visit))
            {
                return null;
            }

            if (TryNumber(input, out var quantity) && quantity > 0 && double.IsFinite(100d / quantity))
            {
                return column with { Quantity = quantity, Unit = unit };
            }

            message = $"Enter a positive amount in {unit}.";
        }

        return null;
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
        UnitInput.SelectedIndex = column.Unit == "ml" ? 1 : 0;
        KcalInput.Text = column.Kcal?.ToString(CultureInfo.InvariantCulture) ?? "";
        ProteinInput.Text = column.Protein?.ToString(CultureInfo.InvariantCulture) ?? "";
        CarbsInput.Text = column.Carbs?.ToString(CultureInfo.InvariantCulture) ?? "";
        FatInput.Text = column.Fat?.ToString(CultureInfo.InvariantCulture) ?? "";
        FiberInput.Text = column.Fibre?.ToString(CultureInfo.InvariantCulture) ?? "";
        FormStatus.Text =
            "Check the unit and every value before saving. Complete missing fields and leave unknown fibre blank.";
        FormStatus.IsVisible = true;
    }
}