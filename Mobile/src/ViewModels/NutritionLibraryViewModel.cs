using System.Text.Json;
using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Service.Supabase;

namespace MomentumGroves.Mobile.ViewModels;

internal sealed class NutritionLibraryViewModel
{
    private readonly SupabaseNutritionStore _store;
    public NutritionLibraryKind Kind { get; }
    public string Query { get; private set; } = "";
    public long? NextCursor { get; private set; }
    public bool Loaded { get; private set; }

    /// <summary>
    /// Holds cursor state for one paginated library browser.
    /// </summary>
    /// <param name="store">The nutrition store.</param>
    /// <param name="kind">The library to browse.</param>
    public NutritionLibraryViewModel(SupabaseNutritionStore store, NutritionLibraryKind kind)
    {
        _store = store;
        Kind = kind;
    }

    /// <summary>
    /// Fetches exactly one cursor page without changing state until it succeeds.
    /// </summary>
    /// <param name="token">Cancels an obsolete browse request.</param>
    /// <returns>The page rows and next cursor.</returns>
    public async Task<(NutritionChoice[] Items, long? Cursor)> ReadAsync(CancellationToken token)
    {
        if (Query.Length > 0)
        {
            var results = await _store.SearchAsync(Kind, Query, NextCursor, token).ConfigureAwait(false);
            return (results.Items.Select(SearchChoice).ToArray(), results.NextAfterId);
        }

        switch (Kind)
        {
            case NutritionLibraryKind.Recipes:
                var recipes = await _store.ReadRecipesAsync(null, NextCursor, token).ConfigureAwait(false);
                return (recipes.Items.Select(RecipeChoice).ToArray(), recipes.NextAfterId);
            case NutritionLibraryKind.Servings:
                var servings = await _store.ReadServingsAsync(null, NextCursor, token).ConfigureAwait(false);
                return (servings.Items.Select(ServingChoice).ToArray(), servings.NextAfterId);
            default:
                var foods = await _store.ReadFoodsAsync(NextCursor, token).ConfigureAwait(false);
                return (foods.Select(FoodChoice).ToArray(), foods.Count == 100 ? foods[^1].Id : null);
        }
    }

    /// <summary>
    /// Advances the cursor after a confirmed page.
    /// </summary>
    /// <param name="cursor">The next cursor, if any.</param>
    public void Apply(long? cursor)
    {
        NextCursor = cursor;
        Loaded = true;
    }

    /// <summary>
    /// Starts a new query without reusing the previous query's cursor.
    /// </summary>
    /// <param name="query">The new search term, or empty for browsing.</param>
    public void Reset(string query)
    {
        Query = query;
        NextCursor = null;
        Loaded = false;
    }

    /// <summary>
    /// Builds a display choice from a server-side search hit.
    /// </summary>
    /// <param name="hit">The matching library item.</param>
    /// <returns>The choice used by the virtualized collection.</returns>
    private NutritionChoice SearchChoice(NutritionSearchHit hit)
    {
        var json = SupabaseNutritionStore.Json;
        return Kind switch
        {
            NutritionLibraryKind.Recipes => RecipeChoice(hit.Source.Deserialize<NutritionRecipe>(json)!),
            NutritionLibraryKind.Servings => ServingChoice(hit.Source.Deserialize<NutritionServing>(json)!),
            _ => FoodChoice(hit.Source.Deserialize<NutritionFood>(json)!)
        };
    }

    /// <summary>
    /// Displays the food's available nutrition per 100 units.
    /// </summary>
    /// <param name="food">The food already present in the page response.</param>
    /// <returns>The display row.</returns>
    private static NutritionChoice FoodChoice(NutritionFood food)
    {
        return new(food.Id, food.Name,
            NutritionLine(new(food.Kcal, food.Protein, food.Carbs, food.Fat, food.Fiber), $"per 100 {food.Unit}"),
            food);
    }

    /// <summary>
    /// Displays the recipe's available totals and weight without loading its detail.
    /// </summary>
    /// <param name="recipe">The recipe summary already available.</param>
    /// <returns>The display row.</returns>
    private static NutritionChoice RecipeChoice(NutritionRecipe recipe)
    {
        var weight = recipe.MealWeightInGrams ?? recipe.FinishedWeight;
        var line = NutritionLine(new(recipe.Kcal, recipe.Protein, recipe.Carbs, recipe.Fat, recipe.Fiber),
            weight is > 0 ? $"{weight:0.#} g total" : "Recipe");
        return new(recipe.Id, recipe.Name, line, recipe);
    }

    /// <summary>
    /// Displays the serving weight and any nutrition supplied in the page response.
    /// </summary>
    /// <param name="serving">The serving summary already available.</param>
    /// <returns>The display row.</returns>
    private static NutritionChoice ServingChoice(NutritionServing serving)
    {
        var size = $"{serving.Weight:0.#} g \u00b7 {serving.SourceName ?? "Source unavailable"}";
        var line = serving.Nutrition is { } basis
            ? NutritionLine(new(basis.Kcal, basis.Protein, basis.Carbs, basis.Fat, basis.Fiber), size)
            : size;
        return new(serving.Id, serving.Name, line, serving);
    }

    /// <summary>
    /// Formats only the nutrients that the loaded row actually contains.
    /// </summary>
    /// <param name="nutrients">The available values.</param>
    /// <param name="basis">The measurement context.</param>
    /// <returns>A compact calorie and macro description.</returns>
    private static string NutritionLine(Nutrients nutrients, string basis)
    {
        var main = nutrients.Kcal is double kcal ? $"{kcal:0.#} kcal \u00b7 {basis}" : basis;
        var macros = new[]
        {
            nutrients.Protein is double protein ? $"P {protein:0.#} g" : null,
            nutrients.Carbs is double carbs ? $"C {carbs:0.#} g" : null,
            nutrients.Fat is double fat ? $"F {fat:0.#} g" : null,
            nutrients.Fiber is double fibre ? $"Fibre {fibre:0.#} g" : null
        }.OfType<string>();
        var details = string.Join(" \u00b7 ", macros);
        return details.Length == 0 ? main : $"{main}\n{details}";
    }

    /// <summary>
    /// Loads the exact source when detail fields are required.
    /// </summary>
    /// <param name="choice">The selected row.</param>
    /// <param name="token">Cancels an obsolete detail request.</param>
    /// <returns>The exact recipe, serving or already loaded food.</returns>
    public async Task<object?> ReadDetailAsync(NutritionChoice choice, CancellationToken token)
    {
        switch (Kind)
        {
            case NutritionLibraryKind.Recipes:
                return (await _store.ReadRecipesAsync(choice.Id, null, token)).Items.SingleOrDefault();
            case NutritionLibraryKind.Servings:
                return (await _store.ReadServingsAsync(choice.Id, null, token)).Items.SingleOrDefault();
            default:
                return choice.Source;
        }
    }
}