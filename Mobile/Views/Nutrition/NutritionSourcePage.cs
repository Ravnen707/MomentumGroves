using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Mobile.DTO.Nutrition;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

internal sealed class NutritionSourcePage : ContentPage
{
    private readonly object _source;
    private readonly Func<object, Page> _editor;
    private readonly Label _status = Text("", true);
    private bool _opening;

    /// <summary>
    /// Shows recipe ingredients or serving nutrition before registering an amount.
    /// </summary>
    /// <param name="source">The exact recipe or serving.</param>
    /// <param name="editor">Creates a diary editor for this source.</param>
    public NutritionSourcePage(object source, Func<object, Page> editor)
    {
        _source = source;
        _editor = editor;
        var layout = new VerticalStackLayout { Padding = 16, Spacing = 10 };
        var canRegister = source switch
        {
            NutritionRecipe recipe => ShowRecipe(layout, recipe),
            NutritionServing serving => ShowServing(layout, serving),
            _ => false
        };

        if (canRegister)
        {
            layout.Children.Add(Action("Register in diary", RegisterAsync, true));
        }

        layout.Children.Add(_status);
        Content = new ScrollView { Content = layout };
    }

    /// <summary>Shows the recipe yield and ingredient quantities before registration.</summary>
    /// <param name="layout">The detail panel.</param>
    /// <param name="recipe">The resolved recipe.</param>
    /// <returns>Whether the recipe has ingredients to register.</returns>
    private bool ShowRecipe(VerticalStackLayout layout, NutritionRecipe recipe)
    {
        Title = recipe.Name;
        var weight = recipe.FinishedWeight ?? recipe.MealWeightInGrams;
        var basis = recipe.FinishedWeight > 0 ? "Finished weight" : "Ingredient weight";
        ShowNutrition(layout, weight > 0 ? $"{basis} {weight:0.###} g" : "Whole recipe",
            new(recipe.Kcal, recipe.Protein, recipe.Carbs, recipe.Fat, recipe.Fiber));
        if (recipe.Ingredients is not { Count: > 0 } ingredients)
        {
            layout.Children.Add(Text("No ingredients are available for this recipe.", true));
            return false;
        }

        var rows = ingredients.Select(item => Text($"{item.Name} · {item.Amount:0.###} {item.Unit}")).ToArray();
        layout.Children.Add(NutritionLayout.Section("Ingredients", rows));
        return true;
    }

    /// <summary>Checks that the serving still has a measurable source.</summary>
    /// <param name="layout">The detail panel.</param>
    /// <param name="serving">The resolved serving.</param>
    /// <returns>Whether the serving can be registered.</returns>
    private bool ShowServing(VerticalStackLayout layout, NutritionServing serving)
    {
        Title = serving.Name;
        if (serving.Nutrition is not { } basis)
        {
            layout.Children.Add(Text("This serving has no measurable source nutrition.", true));
            return false;
        }

        ShowNutrition(layout, $"{serving.Weight:0.##} {serving.Unit} · {serving.SourceName}",
            new(basis.Kcal, basis.Protein, basis.Carbs, basis.Fat, basis.Fiber));
        return true;
    }

    /// <summary>Uses the shared two-column grid for the measured source.</summary>
    /// <param name="layout">The detail panel.</param>
    /// <param name="caption">The measurement and source.</param>
    /// <param name="nutrition">The source's total nutrition.</param>
    private static void ShowNutrition(VerticalStackLayout layout, string caption, Nutrients nutrition)
    {
        var summary = new MealSummary(NutritionLayout.Heading(caption));
        summary.Show(nutrition);
        layout.Children.Add(NutritionLayout.Surface(summary, padding: 12));
    }

    /// <summary>
    /// Opens the quantity editor once per navigation.
    /// </summary>
    /// <returns>The navigation task.</returns>
    private async Task RegisterAsync()
    {
        if (_opening)
        {
            return;
        }

        _opening = true;
        try
        {
            await HomePage.PushSectionAsync(this, _editor(_source));
        }
        catch (Exception exception)
        {
            SetStatus(_status, Error(exception), "ErrorColor");
        }
        finally
        {
            _opening = false;
        }
    }
}
