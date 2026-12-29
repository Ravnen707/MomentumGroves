using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.DTO;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Models;

namespace MomentumGroves.Mobile.ViewModels;

partial class NutritionLibraryViewModel
{
    private object? _submitted;
    private object? _submittedSource;
    private Guid _requestId;
    private ServingCreationViewModel? _foodServing;

    /// <summary>Maps a provider row to its measured basis without reading or parsing display text.</summary>
    /// <param name="source">The row or selected source in its original representation.</param>
    /// <returns>A measurement caption and the available nutrition, preserving missing values.</returns>
    /// <exception cref="ArgumentException">The pending serving has an invalid basis or quantity.</exception>
    public static (string Caption, Nutrients? Values) DescribeSource(object? source)
    {
        return source switch
        {
            FoodDto food => DescribeSource(Snapshot(0, food)),
            NutritionFood food => ($"{(food.Unit == "ml" ? "Drink" : "Food")} · Per 100 {food.Unit}",
                new Nutrients(food.Kcal, food.Protein, food.Carbs, food.Fat, food.Fiber)),
            NutritionRecipe recipe => (RecipeCaption(recipe),
                new Nutrients(recipe.Kcal, recipe.Protein, recipe.Carbs, recipe.Fat, recipe.Fiber)),
            NutritionServing serving => DescribeServing(serving),
            ValueTuple<FoodDto, ServingRequest> pending => DescribePending(pending.Item1, pending.Item2),
            _ => ("Source unavailable", null)
        };
    }

    /// <summary>Shows pending transfer status without revalidating a historical serving name.</summary>
    /// <param name="food">The pending food or drink.</param>
    /// <param name="request">The portion awaiting acknowledgement.</param>
    /// <returns>The measured portion and its unrounded contribution.</returns>
    /// <exception cref="ArgumentException">The pending portion cannot be scaled.</exception>
    private static (string Caption, Nutrients? Values) DescribePending(FoodDto food, ServingRequest request)
    {
        var basis = new Nutrients(food.Kcal, food.Protein, food.Carbs, food.Fat, food.Fiber);
        var caption = $"{request.Weight:0.###} {food.Unit} · Pending sync\nSource: {food.Name}";
        return (caption, ServingRules.Calculate(basis, 100, request.Weight));
    }

    /// <summary>Describes only ingredient counts and weights present on the current recipe row.</summary>
    /// <param name="recipe">The summary or complete recipe.</param>
    /// <returns>The whole-recipe measurement caption.</returns>
    private static string RecipeCaption(NutritionRecipe recipe)
    {
        var count = recipe.Ingredients?.Count;
        var weight = recipe.MealWeightInGrams ?? recipe.FinishedWeight;
        var caption = count == null ? "Whole recipe" : $"Whole recipe · {count} ingredient{(count == 1 ? "" : "s")}";
        return weight > 0 ? $"{caption} · {weight:0.###} g" : caption;
    }

    /// <summary>Distinguishes missing source nutrition from a measured zero.</summary>
    /// <param name="serving">The stored or calculated serving.</param>
    /// <returns>The source and quantity with nutrition when available.</returns>
    private static (string Caption, Nutrients? Values) DescribeServing(NutritionServing serving)
    {
        var kind = serving.RecipeId.HasValue ? "Recipe" : serving.Unit == "ml" ? "Drink" : "Food";
        var caption = serving.SourceName == null ? "Source unavailable" :
            $"{serving.Weight:0.###} {serving.Unit} · {kind}\nSource: {serving.SourceName}";
        var basis = serving.Nutrition;
        return (caption, basis == null ? null : new Nutrients(basis.Kcal, basis.Protein, basis.Carbs, basis.Fat, basis.Fiber));
    }

    /// <summary>Limits source types to those supported by the original record's provider.</summary>
    /// <param name="original">The original record, or null for a new definition.</param>
    /// <returns>The independent libraries to search in order.</returns>
    public NutritionLibraryKind[] SourceKinds(object? original)
    {
        if (Kind == NutritionLibraryKind.Recipes || original is ValueTuple<FoodDto, ServingRequest>)
        {
            return [NutritionLibraryKind.Foods];
        }

        return !Cloud && original is NutritionServing
            ? [NutritionLibraryKind.Recipes]
            : [NutritionLibraryKind.Foods, NutritionLibraryKind.Recipes];
    }

    /// <summary>Uses the shared recipe calculation for a single card's unrounded contribution.</summary>
    /// <param name="item">The reviewed per-hundred ingredient and consumed amount.</param>
    /// <returns>The scaled nutrients for this card.</returns>
    /// <exception cref="DataStoreException">The ingredient quantity or nutrition is invalid.</exception>
    public static Nutrients Contribution(RecipeIngredient item)
    {
        var recipe = CalculateRecipe(new NutritionRecipe(0, item.Name, null, null, null, null, null, null, null, [item]));
        return new Nutrients(recipe.Kcal, recipe.Protein, recipe.Carbs, recipe.Fat, recipe.Fiber);
    }

    /// <summary>Retains the request identity across retries of an unchanged definition and source.</summary>
    /// <param name="original">The exact opened record or null for creation.</param>
    /// <param name="draft">The validated recipe or serving.</param>
    /// <param name="source">The food or recipe selected for a serving.</param>
    /// <returns>The provider acknowledgement task.</returns>
    /// <exception cref="DataStoreException">The provider, account or source is no longer current.</exception>
    /// <exception cref="ArgumentException">The serving fails shared validation.</exception>
    public async Task SubmitDefinitionAsync(object? original, object draft, object? source)
    {
        if (!CurrentAccount || LocalFoodsChanged)
        {
            throw new DataStoreException("The library changed. Reopen it before saving.");
        }

        var sameSource = source == null ? _submittedSource == null : SameDefinition(_submittedSource, source);
        if (!SameDefinition(_submitted, draft) || !sameSource)
        {
            _submitted = draft;
            _submittedSource = source;
            _requestId = Guid.NewGuid();
            _foodServing = null;
        }

        if (original == null && draft is NutritionServing serving && source is NutritionFood or FoodDto)
        {
            await SaveFoodServingAsync(serving, source);
            return;
        }

        await ManageAsync(_requestId, original, draft, source);
    }

    /// <summary>Uses the existing versioned food-serving workflow for a new food-backed portion.</summary>
    /// <param name="serving">The validated name and size.</param>
    /// <param name="source">The reviewed local or Supabase food.</param>
    /// <returns>The account-bound save task.</returns>
    /// <exception cref="DataStoreException">The selected food disappeared or changed.</exception>
    /// <exception cref="ArgumentException">The serving has invalid measurements.</exception>
    private async Task SaveFoodServingAsync(NutritionServing serving, object source)
    {
        var form = _foodServing ??= new ServingCreationViewModel(_foods, _provider);
        if (form.Selected == null)
        {
            await form.LoadAsync(default);
            var food = source switch
            {
                NutritionFood cloud => form.Sources.SingleOrDefault(row => row.CloudId == cloud.Id &&
                    Snapshot(cloud.Id, row) == cloud),
                FoodDto local => form.Sources.SingleOrDefault(row => row.Id == local.Id &&
                    Snapshot(0, row) == Snapshot(0, local)),
                _ => null
            };
            form.Selected = food ?? throw new DataStoreException("The food changed. Select it again.");
        }

        await form.SaveAsync(serving.Name, serving.Weight);
    }
}
