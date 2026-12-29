using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.DTO;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.ViewModels;
using MomentumGroves.Models;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

partial class NutritionLibraryPage
{
    /// <summary>Starts a new recipe or serving without first loading the browser.</summary>
    /// <param name="model">An independent account-bound library cursor.</param>
    /// <returns>The blank definition editor.</returns>
    public static Page CreateDefinition(NutritionLibraryViewModel model)
    {
        return new DefinitionPage(model, null, null, false);
    }

    /// <summary>Resolves the existing serving source before opening a fresh editing session.</summary>
    /// <param name="original">The reviewed provider snapshot.</param>
    /// <param name="clone">Whether to create a new recipe from this snapshot.</param>
    /// <param name="token">Cancels navigation after a search or account change.</param>
    /// <returns>The guarded editor navigation task.</returns>
    /// <exception cref="DataStoreException">The source is cached or the library changed.</exception>
    private async Task OpenManagementAsync(object original, bool clone, CancellationToken token)
    {
        var source = original switch
        {
            ValueTuple<FoodDto, ServingRequest> pending => pending.Item1,
            NutritionServing serving => await _model.ServingSourceAsync(serving),
            _ => null
        };
        token.ThrowIfCancellationRequested();
        if (!_visible || !_model.CurrentAccount || _model.LocalFoodsChanged || _model.Cached)
        {
            throw new DataStoreException("Refresh the library before editing this item.");
        }

        var session = _model.Sources(_model.Kind, "");
        var page = new DefinitionPage(session, original, source, clone);
        page.Saved += () => _reload = true;
        await HomePage.PushSectionAsync(this, page);
    }

    /// <summary>Shares the same form and validation across creation, cloning and editing.</summary>
    private partial class DefinitionPage : ContentPage
    {
        private readonly NutritionLibraryViewModel _model;
        private readonly object? _original;
        private readonly VerticalStackLayout _fields = new() { Padding = 12, Spacing = 12 };
        private readonly Entry _name = Field("Name");
        private readonly Entry _amount;
        private readonly Label _status = Text("", true);
        private readonly MealSummary _total;
        private readonly Label _nameHint = Text("", true);
        private readonly Label _perHundred = Text("", true);
        private readonly Label _unit = Text("g");
        private readonly ContentView _selection = new();
        private object? _source;
        private bool _saving;
        private bool _saved;
        private bool Recipe => _model.Kind == NutritionLibraryKind.Recipes;
        /// <summary>Requests a library refresh once the provider confirms the write.</summary>
        public event Action? Saved;

        /// <summary>Initializes the definition from exact provider values and preserves the original for conflicts.</summary>
        /// <param name="model">The editor's own library cursor.</param>
        /// <param name="original">Definition to edit or copy, or null for a new record.</param>
        /// <param name="source">The resolved food or recipe for a serving.</param>
        /// <param name="clone">Whether to save an independent copy.</param>
        public DefinitionPage(NutritionLibraryViewModel model, object? original, object? source, bool clone)
        {
            _model = model;
            _original = clone ? null : original;
            _source = source;
            var kind = Recipe ? "recipe" : "serving";
            Title = $"{(clone ? "Clone" : original == null ? "Create" : "Edit")} {kind}";
            _amount = Field(Recipe ? "Finished weight" : "Portion size", Keyboard.Numeric);
            _total = new MealSummary(NutritionLayout.Heading(Recipe ? "Recipe total" : "Per serving"));
            RestoreFields(original, clone);
            _fields.Children.Add(Text(Description(), true));
            if (Recipe)
            {
                BuildRecipe(original as NutritionRecipe);
            }
            else
            {
                BuildServing();
            }

            AddFooter(kind);
            Content = new ScrollView { Content = _fields };
            RefreshPreview();
        }

        /// <summary>Explains the storage location of reusable definitions for this provider.</summary>
        /// <returns>The introduction for the active form.</returns>
        private string Description()
        {
            if (_model.Cloud)
            {
                return Recipe ? "Combine ingredients into a reusable recipe." :
                    "Define a reusable portion of a food, drink or recipe.";
            }

            return Recipe ? "Recipes keep a copy of pending ingredients on this phone after PC sync." :
                "Food servings sync with their foods. Recipe servings stay on this phone.";
        }

        /// <summary>Restores unrounded quantities and gives a clone its own editable name.</summary>
        /// <param name="original">The food-backed serving, recipe or cloud serving being edited.</param>
        /// <param name="clone">Whether to suggest a copy name.</param>
        private void RestoreFields(object? original, bool clone)
        {
            _name.MaxLength = 200;
            var (name, amount) = original switch
            {
                NutritionRecipe recipe => (recipe.Name, recipe.FinishedWeight),
                NutritionServing serving => (serving.Name, (double?)serving.Weight),
                ValueTuple<FoodDto, ServingRequest> pending => (pending.Item2.Name, (double?)pending.Item2.Weight),
                _ => ("", (double?)null)
            };
            _name.Text = clone ? $"{name} – copy" : name;
            SetMeasurement(_amount, amount);
            _amount.Unfocused += FormatMeasurement;
        }

        /// <summary>Groups the name prompt with the live totals, separate from save errors.</summary>
        /// <param name="kind">The visible name of the edited record type.</param>
        private void AddFooter(string kind)
        {
            _nameHint.Text = $"Enter a {kind} name to see nutritional totals.";
            _total.Children.Add(_nameHint);
            _total.Children.Add(_perHundred);
            _fields.Children.Add(NutritionLayout.Surface(_total, padding: 12));
            _fields.Children.Add(_status);
            _fields.Children.Add(NutritionLayout.FormActions(Action("Cancel", () => Navigation.PopAsync()),
                Action($"Save {kind}", SaveAsync, true)));
            _amount.TextChanged += (_, _) => RefreshPreview();
            _name.TextChanged += (_, _) => RefreshPreview();
        }

        /// <summary>Builds a serving form limited to compatible food and recipe libraries.</summary>
        private void BuildServing()
        {
            AddSourceSearch();
            _fields.Children.Add(_selection);
            ShowSource();
            _fields.Children.Add(NutritionLayout.Section("Serving details",
                NutritionLayout.Input("Serving name", _name), Text("Portion size", true),
                NutritionLayout.Quantity(_amount, _unit)));
        }

        /// <summary>Renders the original selected source and its unit independently of serving totals.</summary>
        private void ShowSource()
        {
            var name = _source switch
            {
                NutritionFood food => food.Name,
                FoodDto pending => pending.Name,
                NutritionRecipe recipe => recipe.Name,
                _ => null
            };
            _unit.Text = SourceUnit(_source);
            _selection.IsVisible = name != null;
            if (name == null)
            {
                return;
            }

            var (caption, values) = NutritionLibraryViewModel.DescribeSource(_source);
            var heading = new VerticalStackLayout { Children = { NutritionLayout.Heading(name), Text(caption, true) } };
            var summary = new MealSummary(heading);
            summary.Show(values);
            _selection.Content = NutritionLayout.Section("Selected source", summary);
        }

        /// <summary>Identifies the permitted quantity unit without converting mass into volume.</summary>
        /// <param name="source">The selected food or gram-based recipe.</param>
        /// <returns>The source unit or a blank before selection.</returns>
        private static string SourceUnit(object? source)
        {
            return source switch
            {
                NutritionFood food => food.Unit,
                FoodDto local => local.Unit,
                NutritionRecipe => "g",
                _ => ""
            };
        }

        /// <summary>Appends an ingredient or replaces the serving source without carrying a quantity across units.</summary>
        /// <param name="source">The complete selected library item.</param>
        private void SelectSource(object source)
        {
            if (Recipe)
            {
                AddIngredient(NutritionLibraryViewModel.IngredientFrom(source));
                return;
            }

            if (_source != null && SourceUnit(_source) != SourceUnit(source))
            {
                _amount.Text = "";
            }

            _source = source;
            ShowSource();
            RefreshPreview();
        }

        /// <summary>Reads unrounded control values and delegates validation to the management view model.</summary>
        /// <returns>The complete recipe or serving draft.</returns>
        /// <exception cref="ArgumentException">The definition fails shared validation.</exception>
        /// <exception cref="DataStoreException">A measurement or source is unavailable.</exception>
        private object ReadDraft()
        {
            var name = _name.Text ?? "";
            return Recipe
                ? NutritionLibraryViewModel.PrepareRecipe(name, ReadNumber(_amount, true),
                    _ingredients.Select(card => card.Read()).ToList())
                : NutritionLibraryViewModel.PrepareServing(name, ReadNumber(_amount)!.Value, _source);
        }

        /// <summary>Shows the name prompt only for blank names and clears stale totals for invalid drafts.</summary>
        private void RefreshPreview()
        {
            _status.IsVisible = false;
            _nameHint.IsVisible = string.IsNullOrWhiteSpace(_name.Text);
            _perHundred.IsVisible = false;
            try
            {
                var draft = ReadDraft();
                _total.Show(NutritionLibraryViewModel.DescribeSource(draft).Values);
                if (draft is NutritionRecipe { MealWeightInGrams: > 0 } recipe)
                {
                    var kcal = NutritionPortions.Scale(recipe.Kcal, 100, recipe.MealWeightInGrams.Value);
                    _perHundred.Text = $"Per 100 g finished recipe     {NutritionPrecision.Field(kcal):0.##} kcal";
                    _perHundred.IsVisible = kcal.HasValue;
                }
            }
            catch (Exception error) when (error is ArgumentException or DataStoreException)
            {
                _total.Show(null);
            }
        }

        /// <summary>Keeps the active provider and page attached until a dispatched save finishes.</summary>
        /// <returns>Whether Back was consumed.</returns>
        protected override bool OnBackButtonPressed()
        {
            return _saving || base.OnBackButtonPressed();
        }

        /// <summary>Locks inputs and navigation until the provider acknowledges the write.</summary>
        /// <param name="saving">Whether a write is in progress.</param>
        private void SetSaving(bool saving)
        {
            _saving = saving;
            _fields.IsEnabled = !saving && !_saved;
            NavigationPage.SetHasBackButton(this, !saving);
        }

        /// <summary>Submits one validated definition and preserves the draft on rejection.</summary>
        /// <returns>The provider acknowledgement and navigation task.</returns>
        private async Task SaveAsync()
        {
            if (_saving || _saved || !_model.CurrentAccount || _selecting)
            {
                return;
            }

            SetSaving(true);
            try
            {
                var draft = ReadDraft();
                await _model.SubmitDefinitionAsync(_original, draft, _source);
                _saved = true;
                Saved?.Invoke();
                if (Navigation.NavigationStack.LastOrDefault() == this)
                {
                    await Navigation.PopAsync();
                }
            }
            catch (Exception error)
            {
                _status.IsVisible = true;
                SetStatus(_status, error is ArgumentException ? error.Message : Error(error), "ErrorColor");
            }
            finally
            {
                SetSaving(false);
            }
        }
    }
}
