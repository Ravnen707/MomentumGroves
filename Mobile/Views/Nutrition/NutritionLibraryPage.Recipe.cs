using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.ViewModels;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

partial class NutritionLibraryPage
{
    private partial class DefinitionPage
    {
        private readonly List<RecipeIngredientCard> _ingredients = [];
        private readonly VerticalStackLayout _cards = new() { Spacing = 10 };
        private readonly Label _count = NutritionLayout.Heading("Ingredients (0)");

        /// <summary>Restores ingredient snapshots in order and leaves the finished mass optional.</summary>
        /// <param name="recipe">The existing recipe or template, if any.</param>
        private void BuildRecipe(NutritionRecipe? recipe)
        {
            _fields.Children.Add(NutritionLayout.Section("Recipe details", NutritionLayout.Input("Recipe name", _name)));
            AddSourceSearch();
            _fields.Children.Add(_count);
            _fields.Children.Add(_cards);
            foreach (var item in recipe?.Ingredients ?? [])
            {
                AddIngredient(item);
            }

            _fields.Children.Add(Action("+ Manual ingredient", AddManualAsync));
            _fields.Children.Add(NutritionLayout.Section("Finished recipe", Text("Finished weight (optional)"),
                NutritionLayout.Quantity(_amount, Text("g")),
                Text("Enter the final weight in grams to account for weight changes during cooking.", true)));
        }

        /// <summary>Starts a standalone ingredient with editable totals.</summary>
        /// <returns>A completed interaction task.</returns>
        private Task AddManualAsync()
        {
            AddIngredient(new RecipeIngredient(null, "", "g", 100, null, null, null, null, null));
            return Task.CompletedTask;
        }

        /// <summary>Places a measured ingredient alongside the current draft.</summary>
        /// <param name="item">The saved snapshot or manual ingredient.</param>
        private void AddIngredient(RecipeIngredient item)
        {
            var card = new RecipeIngredientCard(item);
            card.Changed += RefreshPreview;
            card.Removed += () =>
            {
                _ingredients.Remove(card);
                _cards.Children.Remove(card);
                UpdateIngredients();
            };
            _ingredients.Add(card);
            _cards.Children.Add(card);
            UpdateIngredients();
        }

        /// <summary>Updates the header and recalculates only after the form is assembled.</summary>
        private void UpdateIngredients()
        {
            _count.Text = $"Ingredients ({_ingredients.Count})";
            if (Content != null)
            {
                RefreshPreview();
            }
        }
    }
}
