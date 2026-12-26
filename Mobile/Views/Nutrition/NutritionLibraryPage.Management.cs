using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.DTO;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.ViewModels;
using MomentumGroves.Models;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

internal sealed partial class NutritionLibraryPage
{
    /// <summary>Offers logging and management without allowing cached details to authorize edits.</summary>
    /// <param name="choice">Selected library row.</param>
    /// <param name="source">Current detail snapshot.</param>
    /// <param name="token">Cancels obsolete selections.</param>
    /// <returns>Completion of navigation or confirmed deletion.</returns>
    private async Task ChooseManagementAsync(NutritionChoice choice, object source, CancellationToken token)
    {
        var actions = new List<string>();
        if (_editor != null)
        {
            actions.Add("View and log");
        }

        if (!_model.Cached)
        {
            actions.Add("Edit");
            if (source is NutritionRecipe)
            {
                actions.Add("Duplicate");
            }
        }

        var selected = await DisplayActionSheet(choice.Name, "Cancel", _model.Cached ? null : "Delete", actions.ToArray());
        if (token.IsCancellationRequested || !_model.CurrentAccount)
        {
            return;
        }

        if (selected == "View and log" && _editor != null)
        {
            await HomePage.PushSectionAsync(this, new NutritionSourcePage(source, _editor));
        }
        else if (selected is "Edit" or "Duplicate")
        {
            await OpenManagementAsync(source, selected == "Duplicate");
        }
        else if (selected == "Delete" && await DisplayAlert("Delete", $"Delete {choice.Name}? " +
                     "Past entries will stay unchanged. Linked servings may need a new source.", "Delete", "Cancel")
                 && !token.IsCancellationRequested)
        {
            _deleting = true;
            NavigationPage.SetHasBackButton(this, false);
            Content!.IsEnabled = false;
            try
            {
                await _model.ManageAsync(Guid.NewGuid(), source, null);
                _reload = true;
            }
            finally
            {
                _deleting = false;
                Content.IsEnabled = true;
                NavigationPage.SetHasBackButton(this, true);
            }
        }
    }

    /// <summary>Opens a draft with exact original measurements retained behind the displayed fields.</summary>
    /// <param name="original">The reviewed definition, or null to create one.</param>
    /// <param name="duplicate">Whether to create a new recipe from the selection.</param>
    /// <returns>The navigation task.</returns>
    private async Task OpenManagementAsync(object? original, bool duplicate = false)
    {
        if (!_visible || !_model.CurrentAccount || _deleting)
        {
            return;
        }

        var recipe = original as NutritionRecipe;
        var serving = original as NutritionServing;
        var editingRecipe = _model.Kind == NutritionLibraryKind.Recipes;
        var page = new ContentPage { Title = editingRecipe ? "Recipe" : "Serving" };
        var fields = new VerticalStackLayout { Padding = 16, Spacing = 10 };
        page.Content = new ScrollView { Content = fields };
        var name = Field("Name");
        name.Text = duplicate ? $"{recipe!.Name} – kopi" : recipe?.Name ?? serving?.Name ?? "";
        var amount = Measurement(editingRecipe ? "Finished weight in g (optional)" : "Quantity in source unit",
            duplicate ? null : recipe?.FinishedWeight ?? serving?.Weight);
        var status = Text();
        var sourceLabel = Text("No source selected");
        object? source = null;
        if (original is ValueTuple<FoodDto, ServingRequest> pending)
        {
            var (pendingFood, pendingServing) = pending;
            source = pendingFood;
            name.Text = pendingServing.Name;
            SetMeasurement(amount, pendingServing.Weight);
        }
        else if (serving != null)
        {
            source = await _model.ServingSourceAsync(serving);
        }

        if (!_visible || !_model.CurrentAccount)
        {
            return;
        }

        fields.Children.Add(name);
        fields.Children.Add(Text(amount.Placeholder, true));
        fields.Children.Add(amount);
        var ingredients = new VerticalStackLayout { Spacing = 12 };
        var readers = new List<Func<RecipeIngredient>>();
        if (editingRecipe)
        {
            if (!_model.Cloud)
            {
                fields.Children.Add(Text("Recipes stay on this phone. Pending foods are copied as ingredient snapshots.", true));
            }

            foreach (var ingredient in recipe?.Ingredients ?? [])
            {
                AddIngredient(ingredients, readers, ingredient);
            }

            fields.Children.Add(ingredients);
            fields.Children.Add(Action("Add manual ingredient", () =>
            {
                AddIngredient(ingredients, readers, new(null, "", "g", 100, null, null, null, null, null));
                return Task.CompletedTask;
            }));
        }
        else
        {
            sourceLabel.Text = SourceLabel(source);
            fields.Children.Add(sourceLabel);
        }

        foreach (var kind in new[] { NutritionLibraryKind.Foods, NutritionLibraryKind.Recipes })
        {
            if (kind == NutritionLibraryKind.Recipes && (editingRecipe || original is ValueTuple<FoodDto, ServingRequest>) ||
                kind == NutritionLibraryKind.Foods && !_model.Cloud && serving != null)
            {
                continue;
            }

            fields.Children.Add(Action(kind == NutritionLibraryKind.Foods ? "Choose food" : "Choose recipe", async () =>
            {
                try
                {
                    var selected = await PickSourceAsync(page, kind);
                    if (selected == null || !_model.CurrentAccount)
                    {
                        return;
                    }

                    if (editingRecipe)
                    {
                        AddIngredient(ingredients, readers, NutritionLibraryViewModel.IngredientFrom(selected));
                    }
                    else
                    {
                        source = selected;
                        sourceLabel.Text = SourceLabel(source);
                    }

                    status.Text = "";
                }
                catch (Exception error)
                {
                    SetStatus(status, Error(error), "ErrorColor");
                }
            }));
        }

        fields.Children.Add(status);
        var requestId = Guid.Empty;
        object? submitted = null;
        foreach (var save in new[] { false, true })
        {
            fields.Children.Add(Action(save ? "Save" : "Preview", async () =>
            {
                if (!fields.IsEnabled || !_model.CurrentAccount)
                {
                    return;
                }

                fields.IsEnabled = false;
                NavigationPage.SetHasBackButton(page, false);
                try
                {
                    object draft = editingRecipe
                        ? NutritionLibraryViewModel.PrepareRecipe(name.Text ?? "", ReadNumber(amount, true),
                            readers.Select(read => read()).ToList())
                        : NutritionLibraryViewModel.PrepareServing(name.Text ?? "", ReadNumber(amount)!.Value, source);
                    if (!save)
                    {
                        SetStatus(status, Preview(draft));
                        return;
                    }

                    if (submitted == null || !NutritionLibraryViewModel.SameDefinition(submitted, draft))
                    {
                        submitted = draft;
                        requestId = Guid.NewGuid();
                    }

                    await _model.ManageAsync(requestId, duplicate ? null : original, draft, source);
                    _reload = true;
                    if (Navigation.NavigationStack.LastOrDefault() == page)
                    {
                        await page.Navigation.PopAsync();
                    }
                }
                catch (Exception error)
                {
                    SetStatus(status, error is ArgumentException ? error.Message : Error(error), "ErrorColor");
                }
                finally
                {
                    fields.IsEnabled = true;
                    NavigationPage.SetHasBackButton(page, true);
                }
            }, primary: save));
        }

        await HomePage.PushSectionAsync(this, page);
    }

    /// <summary>Formats the selected source with its explicit measurement unit.</summary>
    /// <param name="source">The selected food or recipe.</param>
    /// <returns>The source and quantity unit.</returns>
    private static string SourceLabel(object? source)
    {
        return source switch
        {
            NutritionFood food => $"{food.Name} ({food.Unit})",
            FoodDto pending => $"{pending.Name} ({pending.Unit}, pending sync)",
            NutritionRecipe recipe => $"{recipe.Name} (g)",
            _ => "Select an available source"
        };
    }

    /// <summary>Displays the calculated draft using the library's nutrient formatting.</summary>
    /// <param name="draft">Prepared recipe or serving.</param>
    /// <returns>Whole recipe or single serving nutrition.</returns>
    private static string Preview(object draft)
    {
        if (draft is NutritionRecipe recipe)
        {
            return NutritionLibraryViewModel.NutritionLine(new(recipe.Kcal, recipe.Protein, recipe.Carbs,
                recipe.Fat, recipe.Fiber), "Whole recipe");
        }

        var basis = ((NutritionServing)draft).Nutrition!;
        return NutritionLibraryViewModel.NutritionLine(new(basis.Kcal, basis.Protein, basis.Carbs, basis.Fat,
            basis.Fiber), $"{basis.Weight:0.##} {basis.Unit}");
    }

    /// <summary>Uses the shared browser cursor to find sources beyond the first display page.</summary>
    /// <param name="page">The editor presenting the picker.</param>
    /// <param name="kind">Foods or recipes.</param>
    /// <returns>The complete selection, or null on cancellation.</returns>
    private async Task<object?> PickSourceAsync(ContentPage page, NutritionLibraryKind kind)
    {
        var query = await page.DisplayPromptAsync("Search " + kind, "Leave blank to browse.", "Search", "Cancel");
        if (query == null || !_model.CurrentAccount)
        {
            return null;
        }

        var browser = _model.Sources(kind, query);
        do
        {
            await browser.PrepareBrowserPageAsync(default);
            if (!_model.CurrentAccount || browser.LocalFoodsChanged || page.Window == null)
            {
                return null;
            }

            var choices = browser.TakeBrowserPage();
            var labels = choices.Select((choice, index) => $"{index + 1}. {choice.Name} · {choice.Details}").ToList();
            if (browser.HasMore)
            {
                labels.Add("Load more");
            }

            if (labels.Count == 0)
            {
                await page.DisplayAlert("Search", "No matching sources.", "OK");
                return null;
            }

            var selection = await page.DisplayActionSheet("Select source", "Cancel", null, labels.ToArray());
            if (selection != "Load more")
            {
                var index = selection == null ? -1 : labels.IndexOf(selection);
                return index < 0 || !_model.CurrentAccount ? null : await browser.ReadDetailAsync(choices[index], default);
            }
        } while (browser.HasMore);

        return null;
    }

    /// <summary>Builds a numeric field retaining its original measurement until changed.</summary>
    /// <param name="label">Accessible field label.</param>
    /// <param name="value">Original value or blank.</param>
    /// <returns>The configured entry.</returns>
    private static Entry Measurement(string label, double? value)
    {
        var entry = Field(label, Keyboard.Numeric);
        SetMeasurement(entry, value);
        entry.Unfocused += FormatMeasurement;
        return entry;
    }

    /// <summary>Adds a removable ingredient with editable quantity and optional manual nutrition.</summary>
    /// <param name="container">Ingredient layout.</param>
    /// <param name="readers">Active controls in submission order.</param>
    /// <param name="ingredient">Original ingredient values.</param>
    private static void AddIngredient(VerticalStackLayout container, List<Func<RecipeIngredient>> readers,
        RecipeIngredient ingredient)
    {
        var row = new VerticalStackLayout { Spacing = 4 };
        var quantity = Measurement("Amount", ingredient.Amount);
        Func<RecipeIngredient> read;
        if (ingredient.FoodId.HasValue || ingredient.LocalFoodId.HasValue)
        {
            row.Children.Add(Text($"{ingredient.Name} ({ingredient.Unit})"));
            read = () => ingredient with { Amount = ReadNumber(quantity)!.Value };
        }
        else
        {
            var name = Field("Ingredient name");
            name.Text = ingredient.Name;
            var unit = new Picker { ItemsSource = new[] { "g", "ml", "pc" }, SelectedItem = ingredient.Unit };
            row.Children.Add(name);
            row.Children.Add(unit);
            row.Children.Add(Text("Nutrition for the entered amount", true));
            var calories = Measurement("Calories", NutritionPortions.Scale(ingredient.Kcal, ingredient.Amount, 100));
            var protein = Measurement("Protein", NutritionPortions.Scale(ingredient.Protein, ingredient.Amount, 100));
            var carbs = Measurement("Carbohydrates", NutritionPortions.Scale(ingredient.Carbs, ingredient.Amount, 100));
            var fat = Measurement("Fat", NutritionPortions.Scale(ingredient.Fat, ingredient.Amount, 100));
            var fiber = Measurement("Fibre", NutritionPortions.Scale(ingredient.Fiber, ingredient.Amount, 100));
            foreach (var field in new[] { calories, protein, carbs, fat, fiber })
            {
                row.Children.Add(Text(field.Placeholder, true));
                row.Children.Add(field);
            }

            read = () => NutritionLibraryViewModel.ManualIngredient(ingredient,
                new RecipeIngredient(null, name.Text ?? "", unit.SelectedItem as string ?? "",
                    ReadNumber(quantity)!.Value, ReadNumber(calories, true), ReadNumber(protein, true),
                    ReadNumber(carbs, true), ReadNumber(fat, true), ReadNumber(fiber, true)));
        }

        readers.Add(read);
        row.Children.Add(Text("Amount", true));
        row.Children.Add(quantity);
        row.Children.Add(Action("Remove ingredient", () =>
        {
            readers.Remove(read);
            container.Children.Remove(row);
            return Task.CompletedTask;
        }, destructive: true));
        container.Children.Add(row);
    }
}
