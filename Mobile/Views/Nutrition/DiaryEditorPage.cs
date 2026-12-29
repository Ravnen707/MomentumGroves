using System.Globalization;
using System.Text.Json.Nodes;
using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.Service.Supabase;
using MomentumGroves.Mobile.ViewModels;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

internal sealed partial class DiaryEditorPage : ContentPage
{
    /// <summary>Retains the controls and reconciliation state for one draft without pushing a second page.</summary>
    private partial class IntakeForm
    {
        private readonly DiaryEditorViewModel _model;
        private readonly Action<DiaryEntry> _confirmed;
        private readonly Action<DiaryDay> _refreshed;
        private readonly VerticalStackLayout _form = new() { Padding = 12, Spacing = 6 };
        private readonly Entry _name = Field("Name");
        private readonly Entry _amount = Field("Quantity", Keyboard.Numeric);
        private readonly Editor _notes = new() { Placeholder = "Notes", AutoSize = EditorAutoSizeOption.TextChanges };
        private readonly Picker _unit = new() { Title = "Measurement unit", ItemsSource = new[] { "g", "ml", "pc" } };

        private readonly Entry[] _basis =
        [
            Field("Calories", Keyboard.Numeric),
            Field("Protein", Keyboard.Numeric),
            Field("Carbohydrates", Keyboard.Numeric),
            Field("Fat", Keyboard.Numeric),
            Field("Fibre (optional)", Keyboard.Numeric)
        ];

        private readonly Label _status = Text("", true);
        private readonly ContentView _portion = new();
        private string _portionDescription = "";
        private readonly Button _save;
        private readonly Button _review;
        private bool _editableBasis;
        private bool _manualFood;
        private readonly List<(Entry Quantity, CheckBox Remove, NutrientInputs Fields, Nutrients Original)> _ingredients = [];
        private readonly CheckBox _individual = new();
        private CancellationTokenSource? _read;
        private readonly DiaryEditorPage _page;
        private bool _visible => _page._visible && _page.Current;
        public View Layout => _form;
        public bool Locked => _busy || _model.Unconfirmed != null || _finished;
        public bool Finished => _finished;
        public bool Submitting => _submitting;
        private bool _finished;
        private bool _submitting;
        private string? _previousRecipeUnit;
        private bool _busy;

        /// <summary>
        /// Builds a diary editor using the original version and full stored entry.
        /// </summary>
        /// <param name="page">The page hosting this draft.</param>
        /// <param name="store">The nutrition store.</param>
        /// <param name="date">The immutable diary date for the entry.</param>
        /// <param name="entry">The original entry or new template.</param>
        /// <param name="version">The captured version, or null for a new entry.</param>
        /// <param name="confirmed">Receives the confirmed entry.</param>
        /// <param name="refreshed">Receives refreshed diary data after a failed save.</param>
        public IntakeForm(DiaryEditorPage page, SupabaseNutritionStore store, DateOnly date, JsonObject entry,
            string? version,
            Action<DiaryEntry> confirmed, Action<DiaryDay> refreshed)
        {
            _page = page;
            _model = new(store, date, entry, version);
            _confirmed = confirmed;
            _refreshed = refreshed;

            var meal = page._library != null;
            _save = Action(meal ? "Save meal" : "Save entry", SaveAsync, true);
            _review = Action("Refresh and review", ReviewAsync);
            _review.IsVisible = false;
            if (meal)
            {
                BuildMeal();
            }
            else
            {
                BuildPortion(entry, date);
                _form.Children.Add(_portion);
            }

            _form.Children.Add(NutritionLayout.Row(Action("Cancel", CancelAsync), _save));
            _form.Children.Add(_review);
            _form.Children.Add(_status);
        }

        /// <summary>Initializes a manual entry or historical portion edit.</summary>
        /// <param name="entry">The original entry or manual template.</param>
        /// <param name="date">The selected diary date.</param>
        private void BuildPortion(JsonObject entry, DateOnly date)
        {
            var item = FirstIngredient(entry);
            var drink = entry["type"]?.ToString() == "drink";
            var servings = entry["ingredientItems"] is JsonArray { Count: 1 } && item?["servingBasis"] is JsonObject;
            _manualFood = DiaryPortions.IsManualFood(entry);
            var mixed = entry["ingredientItems"] is JsonArray { Count: > 0 } && entry["unit"] is null && !drink &&
                        !_manualFood;
            _editableBasis = drink || item is null || _manualFood;
            _name.Text = entry["name"]?.ToString();
            _name.MaxLength = 200;
            _notes.Text = entry["notes"]?.ToString();
            var label = QuantityLabel(drink, servings, mixed);
            _amount.Placeholder = label;
            SemanticProperties.SetDescription(_amount, label);
            var amount = InitialQuantity(entry, item, drink, servings, mixed);
            _amount.Text = amount.ToString(CultureInfo.CurrentCulture);
            ConfigureUnit(entry, item, drink, servings, mixed);
            AddPortionDetails(entry, date, label, drink, mixed);
            if (!drink && entry["ingredientItems"] is JsonArray { Count: > 1 } items && items.All(node => node is JsonObject))
            {
                AddIngredients(items);
            }

            if (_editableBasis)
            {
                AddNutritionFields(entry, item, drink, amount);
            }

            _form.Children.Add(NutritionLayout.Input("Notes", _notes));
            BindPortionPreview();
        }

        /// <summary>Shows the saved measurement context for a historical or manual portion.</summary>
        /// <param name="entry">Original diary snapshot.</param>
        /// <param name="date">Selected diary date.</param>
        /// <param name="label">Quantity prompt.</param>
        /// <param name="drink">Whether to show a volume suffix.</param>
        /// <param name="mixed">Whether the amount is a meal multiplier.</param>
        private void AddPortionDetails(JsonObject entry, DateOnly date, string label, bool drink, bool mixed)
        {
            var size = NutritionLayout.Input(label, _amount, drink ? "ml" : null);
            var quantity = _unit.IsVisible ? NutritionLayout.Row(size, NutritionLayout.Input("Unit", _unit)) : size;
            var intake = new VerticalStackLayout
                { Spacing = 9, Children = { NutritionLayout.Input("Name", _name), quantity } };
            if (entry["source"] is { } source)
            {
                intake.Children.Add(Text(source.ToString(), true));
            }

            if (mixed)
            {
                intake.Children.Add(Text("A multiplier of 1 keeps the quantities in the original meal.", true));
            }

            var kind = FirstIngredient(entry)?["entryMode"]?.ToString() switch
            {
                "recipe" or "recipe-custom" => "Recipe",
                "serving" => "Serving",
                "search" when entry["unit"]?.ToString() == "ml" => "Drink",
                _ => drink ? "Drink" : "Food"
            };
            _form.Children.Add(Text($"{date:d} \u00b7 {kind}", true));
            _form.Children.Add(NutritionLayout.Section("Intake details", intake));
        }

        /// <summary>Allows individual edits as an alternative to scaling the whole meal.</summary>
        /// <param name="items">Original ingredients in stored order.</param>
        private void AddIngredients(JsonArray items)
        {
            var fields = new VerticalStackLayout { Spacing = 6, IsVisible = false };
            foreach (var item in items.OfType<JsonObject>())
            {
                var serving = item["servingBasis"] is JsonObject;
                var quantity = Field("Quantity", Keyboard.Numeric);
                var value = DiaryPortions.Number(item[serving ? "servingQuantity" : "grams"]);
                quantity.Text = value?.ToString("R", CultureInfo.CurrentCulture);
                var remove = new CheckBox();
                var density = item["entryMode"]?.ToString() == "manual" ? null : item["per100g"] as JsonObject;
                var basis = DiaryPortions.ReadNutrients(item["servingBasis"] as JsonObject ?? density ?? item);
                var nutrition = new NutrientInputs(basis) { IsVisible = false };
                var label = serving ? "per serving" : density != null ? $"per 100 {item["unit"]}" : "for original quantity";
                var edit = new Button { Text = $"Edit nutrition {label}" };
                NutritionLayout.StyleAction(edit);
                edit.Clicked += (_, _) => nutrition.IsVisible = !nutrition.IsVisible;
                nutrition.Changed += UpdatePreview;
                _ingredients.Add((quantity, remove, nutrition, basis));
                quantity.TextChanged += (_, _) => UpdatePreview();
                remove.CheckedChanged += (_, args) =>
                {
                    quantity.IsEnabled = edit.IsEnabled = nutrition.IsEnabled = !args.Value;
                    UpdatePreview();
                };
                fields.Children.Add(NutritionLayout.Input(item["name"]?.ToString() ?? "Ingredient", quantity,
                    serving ? "servings" : item["unit"]?.ToString()));
                fields.Children.Add(new HorizontalStackLayout { Children = { remove, Text("Remove") } });
                fields.Children.Add(edit);
                fields.Children.Add(nutrition);
            }

            _individual.CheckedChanged += (_, args) =>
            {
                fields.IsVisible = args.Value;
                _amount.IsEnabled = !args.Value;
                UpdatePreview();
            };
            _form.Children.Add(new HorizontalStackLayout { Children = { _individual, Text("Edit individual ingredients") } });
            _form.Children.Add(fields);
        }

        /// <summary>Tracks explicit basis changes separately from metadata and quantity edits.</summary>
        private void BindPortionPreview()
        {
            _amount.TextChanged += (_, _) => UpdatePreview();
            _unit.SelectedIndexChanged += (_, _) => UpdatePreview();
            _name.TextChanged += (_, _) => UpdatePreview();
            foreach (var field in _basis)
            {
                field.Unfocused += FormatMeasurement;
                field.TextChanged += (_, _) =>
                {
                    _basisEdited = true;
                    if (_manualFood && _model.Version == null && TryReadNumber(_amount, out var reference) && reference > 0)
                    {
                        _manualReference = reference;
                    }

                    UpdatePreview();
                };
            }

            UpdatePreview();
        }

        private bool _basisEdited;
        private double? _manualReference;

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
                ? DiaryPortions.Number(item?["recipeFinishedWeight"])
                : null;
            var convertibleRecipe = recipeSize is > 0 && recipeUnit is "g" or "ml";
            if (convertibleRecipe)
            {
                _unit.ItemsSource = new[] { recipeUnit!, "pc" };
            }

            var originalUnit = entry["unit"]?.ToString() ?? (_manualFood ? item?["unit"]?.ToString() : null) ?? "g";
            _unit.SelectedIndex = Math.Max(0, _unit.ItemsSource.IndexOf(originalUnit));
            _unit.IsEnabled = (_manualFood || convertibleRecipe || entry["unit"] is null) && !drink;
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
                    value = NutritionPortions.Scale(DiaryPortions.Number(entry[key]), 100, amount);
                }
                else
                {
                    value = DiaryPortions.Number(storedBasis?[key]);
                }

                var newManual = _model.Version == null && string.IsNullOrEmpty(entry["name"]?.ToString());
                SetMeasurement(_basis[index], newManual ? null : value);
            }

            var heading = drink ? "Nutrition per 100 ml" : "Nutrition per 100 units";
            _manualReference = _manualFood && _model.Version != null ? amount : null;
            var manualHeading = _model.Version == null ? "Total nutrition" : $"Nutrition for original quantity ({amount})";
            _form.Children.Add(NutritionLayout.Section(_manualFood ? manualHeading : heading,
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
            return !_busy && _page.Navigation.NavigationStack.LastOrDefault() == _page
                ? _page.Navigation.PopAsync()
                : Task.CompletedTask;
        }

        /// <summary>Cancels a review when leaving the editor.</summary>
        public void CancelReview()
        {
            _read?.Cancel();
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
                var converted = NutritionPortions.ConvertRecipeAmount(amount, wholeRecipeSize, unit == "pc");
                if (converted.HasValue)
                {
                    _amount.Text = converted.Value.ToString("R", CultureInfo.CurrentCulture);
                }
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
        /// <exception cref="DataStoreException">The meal or portion has invalid inputs.</exception>
        private JsonObject BuildEntry()
        {
            var original = _model.Original;
            if (_page._library != null)
            {
                return _page._meal.Build(original, _name.Text ?? "", _notes.Text ?? "");
            }

            if (_individual.IsChecked)
            {
                var quantities = _ingredients.Select(row => row.Remove.IsChecked ? null : ReadNumber(row.Quantity)).ToArray();
                var overrides = _ingredients.Select(row =>
                {
                    var values = row.Remove.IsChecked ? row.Original : row.Fields.Read();
                    return values == row.Original ? null : values;
                }).ToArray();
                return DiaryPortions.EditIngredients(original, _name.Text ?? "", _notes.Text ?? "", quantities, overrides);
            }

            var unit = _unit.IsVisible ? _unit.SelectedItem?.ToString() : original["unit"]?.ToString();
            Nutrients? nutrition = null;
            if (_editableBasis && (_model.Version is null || _basisEdited))
            {
                nutrition = new(ReadNumber(_basis[0], true), ReadNumber(_basis[1], true), ReadNumber(_basis[2], true),
                    ReadNumber(_basis[3], true), ReadNumber(_basis[4], true));
                if (_manualFood && _manualReference is double reference)
                {
                    nutrition = NutritionPortions.ManualTotals(NutrientValue.ResolveInput(nutrition),
                        ReadNumber(_amount)!.Value, reference) ?? throw new DataStoreException("Check the manual nutrition values.");
                }
            }

            return DiaryPortions.Edit(original, _name.Text ?? "", _notes.Text ?? "", ReadNumber(_amount)!.Value, unit,
                nutrition, _model.Version == null);
        }

        /// <summary>
        /// Renders the nutrition and ingredient breakdown for the proposed amount.
        /// </summary>
        private void UpdatePreview()
        {
            try
            {
                ShowPortion(BuildEntry());
            }
            catch (DataStoreException)
            {
                _portion.Content = null;
                _save.IsEnabled = !Locked;
                return;
            }

            _save.IsEnabled = !Locked;
        }

        /// <summary>
        /// Displays stored portion nutrition and ingredient amounts.
        /// </summary>
        /// <param name="entry">The portion to show.</param>
        private void ShowPortion(JsonObject entry)
        {
            var parts = entry["ingredientItems"] is JsonArray items
                ? DiaryPortions.DescribeIngredients(items)
                : entry["ingredients"]?.ToString();
            var (kcal, protein, carbs, fat, fibre) = NutritionPrecision.DisplayValues(DiaryPortions.ReadNutrients(entry));
            var amount = PortionAmount(entry);
            _portionDescription = ($"{kcal:0.##} kcal \u00b7 Protein {protein:0.##} g\nCarbs {carbs:0.##} g " +
                                   $"\u00b7 Fat {fat:0.##} g \u00b7 Fibre {fibre?.ToString("0.##") ?? "unknown"}\n{parts}")
                .TrimEnd();
            var summary = new VerticalStackLayout
            {
                Spacing = 7,
                Children =
                {
                    NutritionLayout.Heading("Portion preview"),
                    NutritionLayout.Row(Text(amount, true),
                        NutritionLayout.IconHeading($"{kcal:0.##} kcal", NutritionSymbol.Calories)),
                    NutritionLayout.Row(Text($"Protein {protein:0.##} g"), Text($"Carbs {carbs:0.##} g")),
                    NutritionLayout.Row(Text($"Fat {fat:0.##} g"),
                        Text(fibre is double grams ? $"Fibre {grams:0.##} g" : "Fibre unknown"))
                }
            };
            if (!string.IsNullOrWhiteSpace(parts))
            {
                summary.Children.Add(Text(parts, true));
            }

            _portion.Content = NutritionLayout.Surface(summary);
        }

        /// <summary>Formats the historical quantity without treating mixed portions as grams.</summary>
        /// <param name="entry">The reviewed diary snapshot.</param>
        /// <returns>The measured amount or mixed portion label.</returns>
        private static string PortionAmount(JsonObject entry)
        {
            if (entry["type"]?.ToString() == "drink")
            {
                return $"{DiaryPortions.Number(entry["ml"] ?? entry["grams"]):0.###} ml";
            }

            return entry["unit"] is { } unit
                ? $"{DiaryPortions.Number(entry["grams"]):0.###} {unit}"
                : "Mixed portion";
        }

        /// <summary>
        /// Submits the entry once and requires reconciliation after an uncertain result.
        /// </summary>
        /// <returns>The save and navigation task.</returns>
        private async Task SaveAsync()
        {
            if (Locked || !_visible)
            {
                return;
            }

            if (_page._selection is { IsCancellationRequested: false })
            {
                SetStatus(_status, "Wait for the selected item to load before saving.");
                return;
            }

            try
            {
                var draft = BuildEntry();
                SetSubmitting(true);
                await SubmitAsync(draft);
            }
            catch (NutritionQueuedException exception)
            {
                await ShowPendingAsync(exception.Message);
            }
            catch (Exception exception)
            {
                await ShowFailureAsync(exception);
            }
            finally
            {
                SetSubmitting(false);
            }
        }

        /// <summary>Locks navigation and input until submission or reconciliation finishes.</summary>
        /// <param name="submitting">Whether an acknowledgement is pending.</param>
        private void SetSubmitting(bool submitting)
        {
            _busy = _submitting = submitting;
            _page._body.IsEnabled = !submitting;
            NavigationPage.SetHasBackButton(_page, !submitting);
            _page.UpdateSearchLock();
            _save.IsEnabled = !Locked;
            _review.IsVisible = _model.Unconfirmed != null && !_finished;
        }

        /// <summary>Checks each selected source before writing one stable snapshot.</summary>
        /// <param name="draft">The validated registration or historical edit.</param>
        /// <returns>The save and acknowledgement task.</returns>
        /// <exception cref="DataStoreException">A selection changed or the store rejected the entry.</exception>
        /// <exception cref="NutritionQueuedException">The entry awaits synchronization.</exception>
        /// <exception cref="NutritionConflictException">The saved version differs from the draft.</exception>
        private async Task SubmitAsync(JsonObject draft)
        {
            SetStatus(_status, "Saving entry…");
            if (!await _page.VerifySelectionAsync())
            {
                SetStatus(_status, "Registration cancelled.");
                return;
            }

            var saved = await _model.SaveAsync(draft);
            await CompleteAsync(saved);
        }

        /// <summary>Closes an already queued draft to prevent duplicate registrations.</summary>
        /// <param name="message">The store's synchronization status.</param>
        /// <returns>The notification and navigation task.</returns>
        private async Task ShowPendingAsync(string message)
        {
            _finished = true;
            SetStatus(_status, message, NutritionLayout.Warning);
            if (_visible)
            {
                await _page.DisplayAlert("Pending synchronization", message, "OK");
            }

            if (_visible && _page.Navigation.NavigationStack.LastOrDefault() == _page)
            {
                await _page.Navigation.PopAsync();
            }
        }

        /// <summary>Preserves the draft and requests review when a write may have reached the server.</summary>
        /// <param name="exception">The validation, verification or submission failure.</param>
        /// <returns>The conflict review task when required.</returns>
        private async Task ShowFailureAsync(Exception exception)
        {
            if (!_visible)
            {
                return;
            }

            var message = Error(exception);
            if (_model.Unconfirmed != null)
            {
                message += " Refresh and review before retrying.";
            }

            SetStatus(_status, message, "ErrorColor");
            if (exception is NutritionConflictException)
            {
                await ReviewCoreAsync();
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
            _page._body.IsEnabled = false;
            try
            {
                await ReviewCoreAsync();
            }
            finally
            {
                _busy = false;
                _page._body.IsEnabled = true;
                _page.UpdateSearchLock();
                _save.IsEnabled = !Locked;
                _review.IsVisible = _model.Unconfirmed != null && !_finished;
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
            if (_ingredients.Count > 0 && !JsonNode.DeepEquals(entry.Entry["ingredientItems"], prior["ingredientItems"]) ||
                entry.Entry["type"]?.ToString() != prior["type"]?.ToString() ||
                entry.Entry["unit"]?.ToString() != prior["unit"]?.ToString() ||
                DiaryPortions.IsManualFood(entry.Entry) != _manualFood ||
                (FirstIngredient(entry.Entry)?["servingBasis"] is JsonObject) !=
                (FirstIngredient(prior)?["servingBasis"] is JsonObject))
            {
                SetStatus(_status, "The entry's measurement changed. Your draft is still here. " +
                                   "Reopen the entry from the diary to edit the new measurement.",
                    NutritionLayout.Warning);
                return;
            }

            if (await _page.DisplayAlert("Review saved entry",
                    $"{entry.Entry["name"]} · {entry.Entry["grams"]} {entry.Entry["unit"]}\n" +
                    $"{_portionDescription}\nNotes: {entry.Entry["notes"]}\nUse this version with your draft?",
                    "Use version", "Keep draft"))
            {
                _model.ReapplyAgainst(entry);
                UpdatePreview();
                SetStatus(_status, "Your inputs were kept. Review the portion preview, then save again.");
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
                await ReviewDayAsync(request.Token);
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested)
            {
                // The editor was closed.
            }
            catch (Exception exception)
            {
                if (_visible)
                {
                    SetStatus(_status, Error(exception), "ErrorColor");
                }
            }
            finally
            {
                _read = null;
            }
        }

        /// <summary>Requires a live server response for the active account before reconciling a write.</summary>
        /// <param name="token">Cancels the day read when leaving the editor.</param>
        /// <returns>The refresh and reconciliation task.</returns>
        /// <exception cref="OperationCanceledException">The editor cancelled the read.</exception>
        /// <exception cref="DataStoreException">The current diary could not be retrieved.</exception>
        private async Task ReviewDayAsync(CancellationToken token)
        {
            var (day, entry) = await _model.ReviewAsync(token);
            if (token.IsCancellationRequested || !_visible)
            {
                return;
            }

            if (day.IsCached)
            {
                SetStatus(_status, "Reconnect to verify the saved entry before retrying.", NutritionLayout.Warning);
                return;
            }

            _refreshed(day);
            await ReconcileAsync(entry);
        }

        /// <summary>Distinguishes confirmed, missing and conflicting diary snapshots.</summary>
        /// <param name="entry">The server record matching this draft's identity, if present.</param>
        /// <returns>The completion, retry decision or edit review task.</returns>
        private async Task ReconcileAsync(DiaryEntry? entry)
        {
            if (entry == null)
            {
                await ReviewMissingAsync();
                return;
            }

            if (JsonNode.DeepEquals(entry.Entry, _model.Unconfirmed))
            {
                await CompleteAsync(entry);
                return;
            }

            if (_model.Version == null)
            {
                SetStatus(_status, "This registration ID already exists. Review the saved entry in the diary.",
                    NutritionLayout.Warning);
                return;
            }

            ShowPortion(entry.Entry);
            await ReviewSavedEntryAsync(entry);
        }

        /// <summary>Allows a missing registration to be retried without recreating a deleted historical entry.</summary>
        /// <returns>The explicit retry decision task.</returns>
        private async Task ReviewMissingAsync()
        {
            if (_model.Version != null)
            {
                SetStatus(_status, "This entry was deleted. Your draft is still here. Return to the diary to register again.",
                    NutritionLayout.Warning);
                return;
            }

            if (await _page.DisplayAlert("Entry is absent",
                    "The refreshed diary has no matching registration. Allow another save with this ID?",
                    "Allow retry", "Keep draft"))
            {
                _model.RetryRegistration();
                SetStatus(_status, "Save again to retry with the same registration ID.", NutritionLayout.Warning);
            }
        }

        /// <summary>
        /// Publishes an acknowledged entry and returns to the preceding page.
        /// </summary>
        /// <param name="entry">The confirmed saved entry.</param>
        /// <returns>The navigation task.</returns>
        private async Task CompleteAsync(DiaryEntry entry)
        {
            _finished = true;
            SetStatus(_status, "Entry saved.");
            _confirmed(entry);
            if (_visible && _page.Navigation.NavigationStack.LastOrDefault() == _page)
            {
                await _page.Navigation.PopAsync();
            }
        }
    }
}
