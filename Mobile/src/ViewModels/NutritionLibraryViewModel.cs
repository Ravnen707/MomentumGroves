using System.Text.Json;
using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Data.Local;
using MomentumGroves.Mobile.DTO;
using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Models;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Service.Supabase;
using static MomentumGroves.Core.Nutrition.FoodLibraryRules;

namespace MomentumGroves.Mobile.ViewModels;

internal sealed class NutritionLibraryViewModel
{
    private const int FoodBatchSize = 100;
    private readonly Queue<NutritionChoice> _pending = new();
    private readonly SupabaseNutritionStore? _store;
    private readonly IFoodStore _foods;
    private readonly DataProvider _provider;
    private readonly int _account;
    private int _localRevision;
    public bool LocalFoodsChanged => _foods is LocalFoodStore local && local.SyncRevision != _localRevision;
    public bool CurrentAccount => _account == _provider.AccountRevision;
    public NutritionLibraryKind Kind { get; }
    public string Query { get; private set; } = "";
    public long? NextCursor { get; private set; }
    public bool Loaded { get; private set; }
    public bool HasMore => _pending.Count > 0 || NextCursor is not null;
    public bool HasFullBrowserPage => _pending.Count >= PageSize;
    public bool Cached { get; private set; }

    /// <summary>
    /// Holds cursor state for one paginated library browser.
    /// </summary>
    /// <param name="store">The nutrition store.</param>
    /// <param name="kind">The library to browse.</param>
    /// <param name="foods">The provider's authorized food management store.</param>
    /// <param name="provider">The active provider and account revision.</param>
    public NutritionLibraryViewModel(SupabaseNutritionStore? store, NutritionLibraryKind kind, IFoodStore foods,
        DataProvider provider)
    {
        _store = store;
        _foods = foods;
        _provider = provider;
        _account = provider.AccountRevision;
        Kind = kind;
        _localRevision = (foods as LocalFoodStore)?.SyncRevision ?? 0;
    }

    /// <summary>Buffers enough rows for the next display page and checks ambiguous full food batches.</summary>
    /// <param name="token">Cancels a superseded library request.</param>
    /// <returns>The task that prepares the next page without consuming its rows.</returns>
    /// <exception cref="DataStoreException">The provider returned a cursor that did not advance.</exception>
    public async Task PrepareBrowserPageAsync(CancellationToken token)
    {
        // Only mobile_foods lacks an explicit continuation flag at its batch limit.
        var checkBoundary = _provider.IsCloud && Kind == NutritionLibraryKind.Foods && Query.Length == 0;
        var required = checkBoundary ? PageSize + 1 : PageSize;
        while (_pending.Count < required && (!Loaded || NextCursor is not null))
        {
            var (items, cursor) = await ReadAsync(token);
            token.ThrowIfCancellationRequested();
            if (!CurrentAccount || LocalFoodsChanged)
            {
                return;
            }

            if (cursor <= NextCursor)
            {
                throw new DataStoreException("The library cursor did not advance. Reopen the library.");
            }

            foreach (var item in items)
            {
                _pending.Enqueue(item);
            }

            Apply(cursor);
        }
    }

    /// <summary>Consumes at most one display page after the browser confirms the request is current.</summary>
    /// <returns>The next buffered matches in provider order.</returns>
    public NutritionChoice[] TakeBrowserPage()
    {
        var page = new NutritionChoice[Math.Min(PageSize, _pending.Count)];
        for (var index = 0; index < page.Length; index++)
        {
            page[index] = _pending.Dequeue();
        }

        return page;
    }

    /// <summary>
    /// Fetches exactly one cursor page without changing state until it succeeds.
    /// </summary>
    /// <param name="token">Cancels an obsolete browse request.</param>
    /// <returns>The page rows and next cursor.</returns>
    public async Task<(NutritionChoice[] Items, long? Cursor)> ReadAsync(CancellationToken token)
    {
        if (!_provider.IsCloud && Kind is NutritionLibraryKind.Foods or NutritionLibraryKind.Servings)
        {
            var query = Query;
            var offset = checked((int)(NextCursor ?? 0));
            var saved = await _foods.GetFoodsAsync(token).ConfigureAwait(false);
            if (Kind == NutritionLibraryKind.Servings)
            {
                var servings = saved.SelectMany(food => food.Servings ?? [], (food, serving) => (food, serving));
                var page = SearchPage(servings, row => row.serving.Name, query, offset);
                return (page.Items.Select(row => LocalServing(row.food, row.serving)).ToArray(), page.NextOffset);
            }

            var matches = SearchPage(saved, food => food.Name, query, offset);
            return (matches.Items.Select(LocalChoice).ToArray(), matches.NextOffset);
        }

        var store = _store ?? throw new DataStoreException("This library requires Supabase.");
        if (Query.Length > 0)
        {
            var results = await store.SearchAsync(Kind, Query, NextCursor, token);
            token.ThrowIfCancellationRequested();
            Cached = results.IsCached;
            return (results.Items.Select(SearchChoice).ToArray(), results.NextAfterId);
        }

        switch (Kind)
        {
            case NutritionLibraryKind.Recipes:
                var recipes = await store.ReadRecipesAsync(null, NextCursor, token).ConfigureAwait(false);
                return (recipes.Items.Select(RecipeChoice).ToArray(), recipes.NextAfterId);
            case NutritionLibraryKind.Servings:
                var servings = await store.ReadServingsAsync(null, NextCursor, token).ConfigureAwait(false);
                return (servings.Items.Select(ServingChoice).ToArray(), servings.NextAfterId);
            default:
                var foods = await store.ReadFoodsAsync(NextCursor, token).ConfigureAwait(false);
                return (foods.Select(FoodChoice).ToArray(), foods.Count == FoodBatchSize ? foods[^1].Id : null);
        }
    }

    /// <summary>Displays pending servings from their actual source without a second nutrition record.</summary>
    /// <param name="food">The pending source.</param>
    /// <param name="serving">The attached request.</param>
    /// <returns>A local serving row for the existing browser.</returns>
    private static NutritionChoice LocalServing(FoodDto food, ServingRequest serving)
    {
        var nutrients = ServingRules.Scale(new(food.Kcal, food.Protein, food.Carbs, food.Fat, food.Fiber), 100,
            serving.Weight);
        var line = NutritionLine(nutrients, $"{serving.Weight:0.##} {food.Unit} · {food.Name} · Pending sync");
        return new NutritionChoice(0, serving.Name, line, serving);
    }

    /// <summary>Shows locally pending foods in the same list without inventing a cloud identity.</summary>
    /// <param name="food">The standalone food with its original device ID.</param>
    /// <returns>A searchable row retaining the local record for management.</returns>
    private NutritionChoice LocalChoice(FoodDto food)
    {
        var line = NutritionLine(new(food.Kcal, food.Protein, food.Carbs, food.Fat, food.Fiber),
            $"per 100 {food.Unit}");
        return new NutritionChoice(0, food.Name + _provider.FoodSuffix, line, food);
    }

    /// <summary>Requires a matching record from the active provider's management store before editing or deleting.</summary>
    /// <param name="choice">The selected browser row, which may be cached or lack a version.</param>
    /// <param name="token">Cancels management when the page or search changes.</param>
    /// <returns>The authorized food with its original ID and concurrency version.</returns>
    /// <exception cref="DataStoreException">The record is unavailable or has changed.</exception>
    public async Task<FoodDto> ResolveFoodAsync(NutritionChoice choice, CancellationToken token)
    {
        if (Kind != NutritionLibraryKind.Foods || !CurrentAccount)
        {
            throw new DataStoreException("Reopen Food Database for the active account.");
        }

        var foods = await _foods.GetFoodsAsync(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var food = choice.Source switch
        {
            FoodDto local when !_provider.IsCloud => foods.SingleOrDefault(item => item.Id == local.Id),
            NutritionFood cloud when _provider.IsCloud => foods.SingleOrDefault(item =>
                item.CloudId == cloud.Id && !string.IsNullOrEmpty(item.CloudVersion)),
            _ => null
        };
        if (food == null || !CurrentAccount)
        {
            throw new DataStoreException("This food is unavailable for editing. Refresh Food Database.");
        }

        var original = choice.Source is FoodDto saved ? Snapshot(choice.Id, saved) : choice.Source as NutritionFood;
        if (original != Snapshot(choice.Id, food))
        {
            throw new DataStoreException("This food changed. Refresh Food Database before continuing.");
        }

        return food;
    }

    /// <summary>Preserves exact nutrient values when comparing a browser row with its management record.</summary>
    /// <param name="id">The browser identifier after matching the provider identity.</param>
    /// <param name="food">The unformatted food record.</param>
    /// <returns>The fields shared by both provider representations.</returns>
    private static NutritionFood Snapshot(long id, FoodDto food)
    {
        return new NutritionFood(id, food.Name, food.Unit, food.Kcal, food.Protein, food.Carbs, food.Fat, food.Fiber);
    }

    /// <summary>Deletes a confirmed provider record using its original version.</summary>
    /// <param name="food">The authorized record the user confirmed.</param>
    /// <returns>The provider's delete task.</returns>
    /// <exception cref="DataStoreException">The active account changed before confirmation.</exception>
    public Task DeleteAsync(FoodDto food)
    {
        if (!CurrentAccount)
        {
            throw new DataStoreException("Reopen Food Database for the active account.");
        }

        return _foods.DeleteAsync(food);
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
        _pending.Clear();
        _localRevision = (_foods as LocalFoodStore)?.SyncRevision ?? 0;
        Query = NormalizeQuery(query);
        Cached = false;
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
        var size =
            $"{serving.Weight:0.##} {(serving.SourceName == null ? "unit unknown" : serving.Unit)} \u00b7 {serving.SourceName ?? "Source unavailable"}";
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

    /// <summary>Resolves the current record before snapshotting a new consumption.</summary>
    /// <param name="choice">The search result selected for intake.</param>
    /// <param name="token">Cancels obsolete lookups.</param>
    /// <returns>The complete record or null when the source disappeared.</returns>
    public async Task<object?> ReadIntakeAsync(NutritionChoice choice, CancellationToken token)
    {
        if (!CurrentAccount || _store == null || choice.Id <= 0)
        {
            return null;
        }

        if (Kind != NutritionLibraryKind.Foods)
        {
            return await ReadDetailAsync(choice, token);
        }

        Cached = false;
        var page = await _store.ReadFoodsAsync(choice.Id - 1, token, () => Cached = true);
        return page.FirstOrDefault(food => food.Id == choice.Id);
    }

    /// <summary>
    /// Loads the exact source when detail fields are required.
    /// </summary>
    /// <param name="choice">The selected row.</param>
    /// <param name="token">Cancels an obsolete detail request.</param>
    /// <returns>The exact recipe, serving or already loaded food.</returns>
    public async Task<object?> ReadDetailAsync(NutritionChoice choice, CancellationToken token)
    {
        if (Kind == NutritionLibraryKind.Foods || !_provider.IsCloud && Kind == NutritionLibraryKind.Servings)
        {
            return choice.Source;
        }

        var store = _store ?? throw new DataStoreException("This library requires Supabase.");
        switch (Kind)
        {
            case NutritionLibraryKind.Recipes:
                Cached = false;
                return await ReadRecipeAsync(store, choice.Id, token);
            case NutritionLibraryKind.Servings:
                var servings = await store.ReadServingsAsync(choice.Id, null, token);
                Cached = servings.IsCached;
                var serving = ReviewServing(servings.Items.SingleOrDefault());
                if (serving?.Nutrition == null || serving.RecipeId == null || Cached)
                {
                    return serving;
                }

                var recipe = await ReadRecipeAsync(store, serving.RecipeId.Value, token);
                if (Cached)
                {
                    return serving;
                }

                return RecipeServing(serving, recipe);
            default:
                return choice.Source;
        }
    }

    /// <summary>Uses the same ordered ingredient arithmetic as the Web recipe library.</summary>
    /// <param name="store">The active account's library.</param>
    /// <param name="id">The selected recipe identifier.</param>
    /// <param name="token">Cancels obsolete reads.</param>
    /// <returns>The recipe including its unrounded nutrition and measured weight.</returns>
    private async Task<NutritionRecipe?> ReadRecipeAsync(SupabaseNutritionStore store, long id, CancellationToken token)
    {
        var page = await store.ReadRecipesAsync(id, null, token);
        Cached = page.IsCached;
        var recipe = page.Items.SingleOrDefault();
        if (recipe?.Ingredients is not { Count: > 0 } ingredients)
        {
            return recipe;
        }

        var totals = RecipeNutrition.Calculate(ingredients.Select(item => (item.Amount,
            new Nutrients(item.Kcal, item.Protein, item.Carbs, item.Fat, item.Fiber))));
        var weight = recipe.FinishedWeight is > 0 ? recipe.FinishedWeight :
            ingredients.All(item => item.Unit == "g") ? ingredients.Sum(item => item.Amount) : (double?)null;
        return recipe with
        {
            MealWeightInGrams = weight, Kcal = totals.Kcal, Protein = totals.Protein,
            Carbs = totals.Carbs, Fat = totals.Fat, Fiber = totals.Fiber
        };
    }

    /// <summary>Applies the shared serving precision to the raw scaled RPC result.</summary>
    /// <param name="serving">An authorized source, including cached responses.</param>
    /// <returns>The same definition with field precision for a new diary snapshot.</returns>
    private static NutritionServing? ReviewServing(NutritionServing? serving)
    {
        if (serving?.Nutrition is not { } basis)
        {
            return serving;
        }

        var fields = ServingRules.Fields(new(basis.Kcal, basis.Protein, basis.Carbs, basis.Fat, basis.Fiber));
        return serving with
        {
            Nutrition = basis with
            {
                Kcal = fields.Kcal, Protein = fields.Protein, Carbs = fields.Carbs, Fat = fields.Fat,
                Fiber = fields.Fiber
            }
        };
    }

    /// <summary>Scales the selected recipe in the same precision as a Web serving.</summary>
    /// <param name="serving">The authorized serving definition.</param>
    /// <param name="recipe">The current associated recipe.</param>
    /// <returns>The reviewed basis or an unavailable serving when its source disappeared.</returns>
    private static NutritionServing RecipeServing(NutritionServing serving, NutritionRecipe? recipe)
    {
        if (recipe?.MealWeightInGrams is not > 0 || recipe.Ingredients is not { Count: > 0 } ||
            recipe.Kcal == null || recipe.Protein == null || recipe.Carbs == null || recipe.Fat == null)
        {
            return serving with { Nutrition = null };
        }

        var basis = new Nutrients(recipe.Kcal, recipe.Protein, recipe.Carbs, recipe.Fat, recipe.Fiber);
        var scaled = ServingRules.Scale(basis, recipe.MealWeightInGrams.Value, serving.Weight);
        return serving with
        {
            Nutrition = new ServingBasis(serving.Name.Trim(), serving.Weight, scaled.Kcal, scaled.Protein,
                scaled.Carbs, scaled.Fat, scaled.Fiber)
        };
    }
}