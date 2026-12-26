using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.DTO.Nutrition;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

internal sealed class NutritionSourcePage : ContentPage
{
    private const string UnknownValue = "unknown";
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
        var canRegister = false;
        if (source is NutritionRecipe recipe)
        {
            Title = recipe.Name;
            ShowNutrition(layout, new(recipe.Kcal, recipe.Protein, recipe.Carbs, recipe.Fat, recipe.Fiber));
            if (recipe.FinishedWeight is > 0)
            {
                layout.Children.Add(Text($"Finished meal weight {recipe.FinishedWeight:0.###} g"));
            }
            else if (recipe.MealWeightInGrams is > 0)
            {
                layout.Children.Add(Text($"Ingredient weight {recipe.MealWeightInGrams:0.###} g"));
            }

            if (recipe.Ingredients is { Count: > 0 } ingredients)
            {
                layout.Children.Add(Text("Ingredients"));
                layout.Children.Add(Text(
                    string.Join("\n", ingredients.Select(item => $"{item.Name} · {item.Amount:0.###} {item.Unit}")),
                    true));
                canRegister = true;
            }
            else
            {
                layout.Children.Add(Text("No ingredients are available for this recipe.", true));
            }
        }
        else if (source is NutritionServing serving)
        {
            Title = serving.Name;
            layout.Children.Add(
                Text(
                    $"{serving.Weight:0.##} {(serving.SourceName == null ? "unit unknown" : serving.Unit)} per serving · {serving.SourceName ?? "Source unavailable"}"));
            if (serving.Nutrition is { } basis)
            {
                ShowNutrition(layout, new(basis.Kcal, basis.Protein, basis.Carbs, basis.Fat, basis.Fiber));
                canRegister = true;
            }
            else
            {
                layout.Children.Add(Text("This serving has no measurable source nutrition.", true));
            }
        }

        if (canRegister)
        {
            layout.Children.Add(Action("Register in diary", RegisterAsync, true));
        }

        layout.Children.Add(_status);
        Content = new ScrollView { Content = layout };
    }

    /// <summary>
    /// Shows the source's nutrition, keeping missing nutrients explicit.
    /// </summary>
    /// <param name="layout">The detail layout.</param>
    /// <param name="nutrition">The source's total nutrition.</param>
    private static void ShowNutrition(VerticalStackLayout layout, Nutrients nutrition)
    {
        nutrition = NutritionPrecision.DisplayValues(nutrition);
        layout.Children.Add(Text($"{nutrition.Kcal?.ToString("0.##") ?? "Unknown"} kcal"));
        layout.Children.Add(Text(
            $"Protein {nutrition.Protein?.ToString("0.##") ?? UnknownValue} g · " +
            $"Carbs {nutrition.Carbs?.ToString("0.##") ?? UnknownValue} g\n" +
            $"Fat {nutrition.Fat?.ToString("0.##") ?? UnknownValue} g · " +
            $"Fibre {nutrition.Fiber?.ToString("0.##") ?? UnknownValue} g"));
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
