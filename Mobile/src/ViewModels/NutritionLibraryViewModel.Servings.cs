using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.DTO.Nutrition;
using static MomentumGroves.Core.Nutrition.FoodLibraryRules;

namespace MomentumGroves.Mobile.ViewModels;

partial class NutritionLibraryViewModel
{
    /// <summary>Identifies cloud summaries that lack a calculated portion on the next display page.</summary>
    /// <returns>Whether the page requires source lookups before it can be displayed.</returns>
    private bool NeedsServingSources()
    {
        return _provider.IsCloud && Kind == NutritionLibraryKind.Servings &&
               _pending.Take(PageSize).Any(choice => choice.Source is NutritionServing { Nutrition: null, SourceName: not null });
    }

    /// <summary>Resolves each distinct source once per visible page without consuming rows on failure.</summary>
    /// <param name="token">Cancels obsolete searches or navigation.</param>
    /// <returns>Completion of the account-checked card update.</returns>
    /// <exception cref="DataStoreException">The provider is unavailable or rejects a read.</exception>
    private async Task PrepareServingCardsAsync(CancellationToken token)
    {
        var store = _store ?? throw new DataStoreException("This library requires Supabase.");
        var page = _pending.Take(PageSize).ToArray();
        var missing = page.Select(choice => choice.Source).OfType<NutritionServing>()
            .Where(item => item.Nutrition == null && item.SourceName != null).ToArray();
        var foods = new Dictionary<long, NutritionFood>();
        var recipes = new Dictionary<long, NutritionRecipe>();
        var cached = Cached;
        foreach (var id in missing.Select(item => item.FoodId).OfType<long>().Distinct().Order())
        {
            token.ThrowIfCancellationRequested();
            if (!CurrentAccount || id <= 0 || foods.ContainsKey(id))
            {
                continue;
            }

            var batch = await store.ReadFoodsAsync(id - 1, token, () => cached = true, optional: true);
            foreach (var food in batch)
            {
                foods.TryAdd(food.Id, food);
            }
        }

        foreach (var id in missing.Select(item => item.RecipeId).OfType<long>().Distinct())
        {
            token.ThrowIfCancellationRequested();
            if (!CurrentAccount || id <= 0)
            {
                continue;
            }

            var detail = await store.ReadRecipesAsync(id, null, token, optional: true);
            cached |= detail.IsCached;
            if (detail.Items.SingleOrDefault(item => item.Id == id) is { Ingredients.Count: > 0 } recipe)
            {
                recipes.Add(id, CalculateRecipe(recipe));
            }
        }

        token.ThrowIfCancellationRequested();
        if (!CurrentAccount || !_pending.Take(page.Length).SequenceEqual(page))
        {
            return;
        }

        var cards = page.Select(choice => ServingCard(choice, foods, recipes)).ToArray();
        _pending.RemoveRange(0, page.Length);
        _pending.InsertRange(0, cards);
        Cached = cached;
    }

    /// <summary>Uses the saved quantity and compatible source, retaining missing values and the original identity.</summary>
    /// <param name="choice">Serving list or search row.</param>
    /// <param name="foods">Food and drink measurements per hundred units.</param>
    /// <param name="recipes">Whole recipes with measured yields.</param>
    /// <returns>The calculated card or the original row when no compatible source is available.</returns>
    private static NutritionChoice ServingCard(NutritionChoice choice, Dictionary<long, NutritionFood> foods,
        Dictionary<long, NutritionRecipe> recipes)
    {
        if (choice.Source is not NutritionServing { Nutrition: null, SourceName: not null } serving)
        {
            return choice;
        }

        if (serving is { FoodId: long foodId, RecipeId: null } && foods.TryGetValue(foodId, out var food) &&
            food.Unit == serving.Unit && food.Unit is "g" or "ml")
        {
            return ServingChoice(serving with { Nutrition = FoodServingBasis(serving, food) });
        }

        return serving is { RecipeId: long recipeId, FoodId: null } && recipes.TryGetValue(recipeId, out var recipe)
            ? ServingChoice(RecipeServing(serving, recipe))
            : choice;
    }

    /// <summary>Scales food or drink nutrition without applying editor name restrictions to saved rows.</summary>
    /// <param name="serving">The named portion in the source unit.</param>
    /// <param name="food">The source measured per hundred grams or millilitres.</param>
    /// <returns>Unrounded nutrition for the portion.</returns>
    /// <exception cref="ArgumentException">The quantity or nutrition cannot be scaled.</exception>
    private static ServingBasis FoodServingBasis(NutritionServing serving, NutritionFood food)
    {
        var values = ServingRules.Calculate(new(food.Kcal, food.Protein, food.Carbs, food.Fat, food.Fiber), 100, serving.Weight);
        return new(serving.Name, serving.Weight, values.Kcal, values.Protein, values.Carbs, values.Fat, values.Fiber, food.Unit);
    }
}
