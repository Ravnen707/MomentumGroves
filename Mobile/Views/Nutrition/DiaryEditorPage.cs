using System.Globalization;
using System.Text.Json.Nodes;
using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.Service.Supabase;
using MomentumGroves.Mobile.ViewModels;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

internal sealed class DiaryEditorPage : ContentPage
{
    private readonly DiaryEditorViewModel _model;
    private readonly Action<DiaryEntry> _confirmed;
    private readonly Action<DiaryDay> _refreshed;
    private readonly VerticalStackLayout _form = new() { Padding = 12, Spacing = 6 };
    private readonly Entry _name = Field("Name");
    private readonly Entry _amount;
    private readonly Editor _notes = new() { Placeholder = "Notes", TextColor = NutritionLayout.Ink, AutoSize = EditorAutoSizeOption.TextChanges };
    private readonly Picker _unit = new() { TextColor = NutritionLayout.Ink, Title = "Measurement unit", ItemsSource = new[] { "g", "ml", "pc" } };
    private readonly Entry[] _basis =
    [
        Field("Calories", Keyboard.Numeric), Field("Protein", Keyboard.Numeric), Field("Carbohydrates", Keyboard.Numeric),
        Field("Fat", Keyboard.Numeric), Field("Fibre (optional)", Keyboard.Numeric)
    ];
    private readonly Label _status = Text("", true);
    private readonly ContentView _portion = new();
    private string _portionDescription = "";
    private readonly Button _save;
    private readonly Button _review;
    private readonly bool _editableBasis;
    private readonly bool _manualFood;
    private CancellationTokenSource? _read;
    private bool _visible;
    private bool _submitting;
    private string? _previousRecipeUnit;
    private bool _busy;

    /// <summary>
    /// Builds a diary editor using the original version and full stored entry.
    /// </summary>
    /// <param name="store">The nutrition store.</param>
    /// <param name="date">The immutable diary date for the entry.</param>
    /// <param name="entry">The original entry or new template.</param>
    /// <param name="version">The captured version, or null for a new entry.</param>
    /// <param name="confirmed">Receives the confirmed entry.</param>
    /// <param name="refreshed">Receives refreshed diary data after a failed save.</param>
    /// <param name="dayAccent">The confirmed colour of the selected diary date.</param>
    public DiaryEditorPage(SupabaseNutritionStore store, DateOnly date, JsonObject entry, string? version,
        Action<DiaryEntry> confirmed, Action<DiaryDay> refreshed, Color dayAccent)
    {
        _model = new(store, date, entry, version);
        _confirmed = confirmed;
        _refreshed = refreshed;
        Title = version is null ? "Register intake" : "Edit entry";
        BackgroundColor = NutritionLayout.Canvas;
        var item = FirstIngredient(entry);
        var drink = entry["type"]?.ToString() == "drink";
        var servings = entry["ingredientItems"] is JsonArray { Count: 1 } && item?["servingBasis"] is JsonObject;
        _manualFood = DiaryPortions.IsManualFood(entry);
        var mixed = entry["ingredientItems"] is JsonArray { Count: > 0 } && entry["unit"] is null && !drink && !_manualFood;
        _editableBasis = drink || item is null || _manualFood;
        _name.Text = entry["name"]?.ToString();
        _name.MaxLength = 200;
        _notes.Text = entry["notes"]?.ToString();
        var label = QuantityLabel(drink, servings, mixed);
        _amount = Field(label, Keyboard.Numeric);
        var amount = InitialQuantity(entry, item, drink, servings, mixed);
        _amount.Text = amount.ToString(CultureInfo.CurrentCulture);
        ConfigureUnit(entry, item, drink, servings, mixed);
        var size = NutritionLayout.Input(label, _amount, drink ? "ml" : null);
        var quantity = _unit.IsVisible ? NutritionLayout.Row(size, NutritionLayout.Input("Unit", _unit)) : size;
        var intake = new VerticalStackLayout { Spacing = 9, Children = { NutritionLayout.Input("Name", _name), quantity } };
        if (mixed)
        {
            intake.Children.Add(Text("A multiplier of 1 keeps the quantities in the original meal.", true));
        }
        _form.Children.Add(Text($"{date:d} \u00b7 {(drink ? "Drink" : "Food")}", true));
        var intakeCard = NutritionLayout.Section("Intake details", intake);
        NutritionLayout.Tint(intakeCard, dayAccent);
        _form.Children.Add(intakeCard);
        if (_editableBasis)
        {
            AddNutritionFields(entry, item, drink, amount);
        }
        _initialBasis = _basis.Select(field => field.Text).ToArray();
        _form.Children.Add(NutritionLayout.Input("Notes", _notes));
        _form.Children.Add(Action("Preview portion", PreviewAsync));
        _save = Action("Save entry", SaveAsync, true);
        _review = Action("Refresh and review", ReviewAsync);
        _review.IsVisible = false;
        _form.Children.Add(_portion);
        _form.Children.Add(NutritionLayout.Row(Action("Cancel", CancelAsync), _save));
        _form.Children.Add(_review);
        _form.Children.Add(_status);
        Content = new ScrollView { Content = _form };
        ShowPortion(entry);
    }

    private readonly string?[] _initialBasis;

    /// <summary>
    /// Selects the quantity prompt for the current entry.
    /// </summary>
    /// <param name="drink">Whether the entry is a drink.</param>
    /// <param name="servings">Whether the quantity counts servings.</param>
    /// <param name="mixed">Whether the quantity scales a mixed meal.</param>
    /// <returns>The visible field label.</returns>
    private static string QuantityLabel(bool drink, bool servings, bool mixed)
    {
        if (drink)
        {
            return "Volume (ml)";
        }

        if (servings)
        {
            return "Number of servings";
        }

        return mixed ? "Portion multiplier" : "Consumed quantity";
    }

    /// <summary>
    /// Reads the initial quantity using the stored measurement precedence.
    /// </summary>
    /// <param name="entry">The original entry.</param>
    /// <param name="item">Its first ingredient, if present.</param>
    /// <param name="drink">Whether the entry is a drink.</param>
    /// <param name="servings">Whether the quantity counts servings.</param>
    /// <param name="mixed">Whether the quantity scales a mixed meal.</param>
    /// <returns>The quantity shown before editing.</returns>
    private static double InitialQuantity(JsonObject entry, JsonObject? item, bool drink, bool servings, bool mixed)
    {
        if (servings)
        {
            return DiaryPortions.Number(item?["servingQuantity"]) ?? 1;
        }

        if (mixed)
        {
            return 1;
        }

        var volume = drink ? entry["ml"] : null;
        return DiaryPortions.Number(volume ?? entry["grams"] ?? item?["grams"]) ?? 100;
    }

    /// <summary>
    /// Configures the available units before attaching the recipe conversion handler.
    /// </summary>
    /// <param name="entry">The original entry.</param>
    /// <param name="item">Its first ingredient, if present.</param>
    /// <param name="drink">Whether the entry is a drink.</param>
    /// <param name="servings">Whether the quantity counts servings.</param>
    /// <param name="mixed">Whether the quantity scales a mixed meal.</param>
    private void ConfigureUnit(JsonObject entry, JsonObject? item, bool drink, bool servings, bool mixed)
    {
        var recipeUnit = item?["recipeMeasurementUnit"]?.ToString();
        var recipeSize = entry["ingredientItems"] is JsonArray { Count: 1 }
            ? DiaryPortions.Number(item?["recipeFinishedWeight"]) : null;
        var convertibleRecipe = recipeSize is > 0 && recipeUnit is "g" or "ml";
        if (convertibleRecipe)
        {
            _unit.ItemsSource = new[] { recipeUnit!, "pc" };
        }
        var originalUnit = entry["unit"]?.ToString() ?? (_manualFood ? item?["unit"]?.ToString() : null) ?? "g";
        _unit.SelectedIndex = Math.Max(0, _unit.ItemsSource.IndexOf(originalUnit));
        _unit.IsEnabled = (_editableBasis || convertibleRecipe) && !drink;
        if (convertibleRecipe)
        {
            _previousRecipeUnit = originalUnit;
            _unit.SelectedIndexChanged += (_, _) => ConvertRecipeAmount(recipeSize!.Value);
        }

        _unit.IsVisible = !drink && !servings && !mixed;
    }

    /// <summary>
    /// Populates manual totals or the stored nutrition basis for editable entries.
    /// </summary>
    /// <param name="entry">The original entry.</param>
    /// <param name="item">Its first ingredient, if present.</param>
    /// <param name="drink">Whether the entry is a drink.</param>
    /// <param name="amount">The initial quantity used to derive a missing basis.</param>
    private void AddNutritionFields(JsonObject entry, JsonObject? item, bool drink, double amount)
    {
        var storedBasis = (drink ? entry["per100ml"] : entry["per100g"] ?? item?["per100g"]) as JsonObject;
        var keys = new[] { "kcal", "protein", "carbs", "fat", "fiber" };
        for (var index = 0; index < keys.Length; index++)
        {
            var key = keys[index];
            double? value;
            if (_manualFood)
            {
                value = DiaryPortions.Number(entry[key]);
            }
            else if (storedBasis is null && amount > 0)
            {
                value = DiaryPortions.Number(entry[key]) * 100 / amount;
            }
            else
            {
                value = DiaryPortions.Number(storedBasis?[key]);
            }

            _basis[index].Text = value?.ToString(CultureInfo.CurrentCulture);
        }

        var heading = drink ? "Nutrition per 100 ml" : "Nutrition per 100 units";
        _form.Children.Add(NutritionLayout.Section(_manualFood ? "Total nutrition" : heading,
            NutritionLayout.Input("Calories", _basis[0], "kcal"),
            NutritionLayout.Row(NutritionLayout.Input("Protein", _basis[1], "g"),
                NutritionLayout.Input("Carbohydrates", _basis[2], "g")),
            NutritionLayout.Row(NutritionLayout.Input("Fat", _basis[3], "g"),
                NutritionLayout.Input("Fibre (optional)", _basis[4], "g"))));
    }

    /// <summary>
    /// Leaves the form using the same navigation as the page back action.
    /// </summary>
    /// <returns>The navigation task.</returns>
    private Task CancelAsync()
    {
        return !_busy && Navigation.NavigationStack.LastOrDefault() == this ? Navigation.PopAsync() : Task.CompletedTask;
    }

    /// <summary>
    /// Enables feedback while the editor is visible.
    /// </summary>
    protected override void OnAppearing()
    {
        base.OnAppearing();
        _visible = true;
    }

    /// <summary>
    /// Keeps the form attached while a submitted write awaits confirmation.
    /// </summary>
    /// <returns>Whether back navigation was handled.</returns>
    protected override bool OnBackButtonPressed()
    {
        return _submitting || base.OnBackButtonPressed();
    }

    /// <summary>
    /// Cancels obsolete review reads while allowing submitted writes to finish.
    /// </summary>
    protected override void OnDisappearing()
    {
        _visible = false;
        _read?.Cancel();
        base.OnDisappearing();
    }

    /// <summary>
    /// Converts the displayed recipe amount between measured units and whole recipe equivalents.
    /// </summary>
    /// <param name="wholeRecipeSize">The measured size of one entire recipe.</param>
    private void ConvertRecipeAmount(double wholeRecipeSize)
    {
        if (_unit.SelectedItem is not string unit || unit == _previousRecipeUnit)
        {
            return;
        }

        _previousRecipeUnit = unit;
        try
        {
            var amount = ReadNumber(_amount)!.Value;
            _amount.Text = (unit == "pc" ? amount / wholeRecipeSize : amount * wholeRecipeSize).ToString("G15", CultureInfo.CurrentCulture);
        }
        catch (MomentumGroves.Mobile.Data.DataStoreException)
        {
            // Leave unfinished numeric input available for correction.
        }
    }

    /// <summary>
    /// Extracts the first ingredient when the entry has a structured breakdown.
    /// </summary>
    /// <param name="entry">The diary entry.</param>
    /// <returns>The first editable ingredient, if any.</returns>
    private static JsonObject? FirstIngredient(JsonObject entry)
    {
        return (entry["ingredientItems"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault();
    }

    /// <summary>
    /// Builds the intended entry while retaining its ID and source fields.
    /// </summary>
    /// <returns>The validated replacement entry.</returns>
    private JsonObject BuildEntry()
    {
        var original = _model.Original;
        var unit = _unit.IsVisible ? _unit.SelectedItem?.ToString() : original["unit"]?.ToString();
        Nutrients? nutrition = null;
        if (_editableBasis && (_model.Version is null || !_basis.Select(field => field.Text).SequenceEqual(_initialBasis) ||
            _useDraftBasis))
        {
            nutrition = new(ReadNumber(_basis[0]), ReadNumber(_basis[1]), ReadNumber(_basis[2]), ReadNumber(_basis[3]), ReadNumber(_basis[4], true));
        }
        return DiaryPortions.Edit(original, _name.Text ?? "", _notes.Text ?? "", ReadNumber(_amount)!.Value, unit, nutrition);
    }

    private bool _useDraftBasis;

    /// <summary>
    /// Renders the nutrition and ingredient breakdown for the proposed amount.
    /// </summary>
    /// <returns>A completed task after rendering.</returns>
    private Task PreviewAsync()
    {
        try
        {
            ShowPortion(BuildEntry());
            _status.Text = "Portion preview";
        }
        catch (Exception exception)
        {
            _status.Text = Error(exception);
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// Displays stored portion nutrition and ingredient amounts.
    /// </summary>
    /// <param name="entry">The portion to show.</param>
    private void ShowPortion(JsonObject entry)
    {
        var parts = entry["ingredientItems"] is JsonArray items ? DiaryPortions.DescribeIngredients(items) : entry["ingredients"]?.ToString();
        var kcal = DiaryPortions.Number(entry["kcal"]);
        var protein = DiaryPortions.Number(entry["protein"]);
        var carbs = DiaryPortions.Number(entry["carbs"]);
        var fat = DiaryPortions.Number(entry["fat"]);
        var fibre = DiaryPortions.Number(entry["fiber"]);
        string amount;
        if (entry["type"]?.ToString() == "drink")
        {
            amount = $"{DiaryPortions.Number(entry["ml"] ?? entry["grams"]):0.###} ml";
        }
        else
        {
            amount = entry["unit"] is { } unit
                ? $"{DiaryPortions.Number(entry["grams"]):0.###} {unit}" : "Mixed portion";
        }
        _portionDescription = $"{kcal:0.#} kcal \u00b7 Protein {protein:0.#} g\nCarbs {carbs:0.#} g \u00b7 Fat {fat:0.#} g \u00b7 Fibre {fibre?.ToString("0.#") ?? "unknown"}\n{parts}".TrimEnd();
        var summary = new VerticalStackLayout
        {
            Spacing = 7,
            Children =
            {
                NutritionLayout.Heading("Portion preview"),
                NutritionLayout.Row(Text(amount, true), NutritionLayout.IconHeading($"{kcal:0.#} kcal", NutritionSymbol.Calories)),
                NutritionLayout.Row(Text($"Protein {protein:0.#} g"), Text($"Carbs {carbs:0.#} g")),
                NutritionLayout.Row(Text($"Fat {fat:0.#} g"), Text(fibre is double grams ? $"Fibre {grams:0.#} g" : "Fibre unknown"))
            }
        };
        if (!string.IsNullOrWhiteSpace(parts))
        {
            summary.Children.Add(Text(parts, true));
        }
        _portion.Content = NutritionLayout.Surface(summary, highlight: true);
    }

    /// <summary>
    /// Submits the entry once and requires reconciliation after an uncertain result.
    /// </summary>
    /// <returns>The save and navigation task.</returns>
    private async Task SaveAsync()
    {
        if (_busy || _model.Unconfirmed is not null)
        {
            return;
        }

        JsonObject draft;
        try
        {
            draft = BuildEntry();
        }
        catch (Exception exception)
        {
            _status.Text = Error(exception);
            return;
        }

        _busy = true;
        _form.IsEnabled = false;
        _submitting = true;
        NavigationPage.SetHasBackButton(this, false);
        _status.Text = "Saving entry…";
        try
        {
            var saved = await _model.SaveAsync(draft);
            await CompleteAsync(saved);
        }
        catch (NutritionQueuedException exception)
        {
            _status.Text = exception.Message;
            if (_visible)
            {
                await Navigation.PopAsync();
            }
        }
        catch (Exception exception)
        {
            if (_visible)
            {
                _status.Text = $"{Error(exception)} Refresh and review before retrying.";
                if (exception is MomentumGroves.Mobile.Data.NutritionConflictException)
                {
                    await ReviewCoreAsync();
                }
            }
        }
        finally
        {
            _submitting = false;
            NavigationPage.SetHasBackButton(this, true);
            _busy = false;
            _form.IsEnabled = true;
            _save.IsEnabled = _model.Unconfirmed is null;
            _review.IsVisible = !_save.IsEnabled;
        }
    }

    /// <summary>
    /// Refreshes the current diary and prompts before rebasing a draft.
    /// </summary>
    /// <returns>The review task.</returns>
    private async Task ReviewAsync()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        _form.IsEnabled = false;
        try
        {
            await ReviewCoreAsync();
        }
        finally
        {
            _busy = false;
            _form.IsEnabled = true;
            _save.IsEnabled = _model.Unconfirmed is null;
            _review.IsVisible = !_save.IsEnabled;
        }
    }

    /// <summary>
    /// Checks measurement compatibility before applying a draft to a newer version.
    /// </summary>
    /// <param name="entry">The refreshed version shown in the editor.</param>
    /// <returns>The user decision and draft update task.</returns>
    private async Task ReviewSavedEntryAsync(DiaryEntry entry)
    {
        var prior = _model.Original;
        if (entry.Entry["type"]?.ToString() != prior["type"]?.ToString() ||
            entry.Entry["unit"]?.ToString() != prior["unit"]?.ToString() ||
            DiaryPortions.IsManualFood(entry.Entry) != _manualFood ||
            (FirstIngredient(entry.Entry)?["servingBasis"] is JsonObject) !=
            (FirstIngredient(prior)?["servingBasis"] is JsonObject))
        {
            _status.Text = "The entry's measurement changed. Your draft is still here. " +
                "Reopen the entry from the diary to edit the new measurement.";
            return;
        }
        if (await DisplayAlert("Review saved entry",
                $"{entry.Entry["name"]} · {entry.Entry["grams"]} {entry.Entry["unit"]}\n" +
                $"{_portionDescription}\nNotes: {entry.Entry["notes"]}\nUse this version with your draft?",
                "Use version", "Keep draft"))
        {
            _useDraftBasis = _editableBasis && !_basis.Select(field => field.Text).SequenceEqual(_initialBasis);
            _model.ReapplyAgainst(entry);
            _status.Text = "Your inputs were kept. Review the portion preview, then save again.";
        }
    }

    /// <summary>
    /// Reconciles a lost response and asks before retrying or using a newer version.
    /// </summary>
    /// <returns>The review task.</returns>
    private async Task ReviewCoreAsync()
    {
        if (!_visible)
        {
            return;
        }

        using var request = new CancellationTokenSource();
        _read = request;
        try
        {
            var (day, entry) = await _model.ReviewAsync(request.Token);
            if (request.IsCancellationRequested || !_visible)
            {
                return;
            }

            _refreshed(day);
            if (entry is not null && JsonNode.DeepEquals(entry.Entry, _model.Unconfirmed))
            {
                await CompleteAsync(entry);
                return;
            }

            if (entry is null && _model.Version is null)
            {
                if (await DisplayAlert("Entry is absent", "The registration is absent from the refreshed diary. Register it again only if you still want it logged.",
                    "Allow retry", "Keep draft"))
                {
                    _model.RetryRegistration();
                    _status.Text = "Tap Save entry to retry with the same registration ID.";
                }
                return;
            }

            if (entry is null)
            {
                _status.Text = "This entry was deleted. Your draft is still here. Return to the diary to register a new entry.";
                return;
            }

            ShowPortion(entry.Entry);
            if (_model.Version is null)
            {
                _status.Text = "An entry with this registration ID already exists. Review it in the diary before making another registration.";
                return;
            }

            await ReviewSavedEntryAsync(entry);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // The editor was closed.
        }
        catch (Exception exception)
        {
            if (_visible)
            {
                _status.Text = Error(exception);
            }
        }
        finally
        {
            _read = null;
        }
    }

    /// <summary>
    /// Publishes an acknowledged entry and returns to the preceding page.
    /// </summary>
    /// <param name="entry">The confirmed saved entry.</param>
    /// <returns>The navigation task.</returns>
    private async Task CompleteAsync(DiaryEntry entry)
    {
        _confirmed(entry);
        if (_visible && Navigation.NavigationStack.LastOrDefault() == this)
        {
            await Navigation.PopAsync();
        }
    }
}
