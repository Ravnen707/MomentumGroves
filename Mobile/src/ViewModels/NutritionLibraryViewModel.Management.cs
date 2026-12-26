using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Data.Local;
using MomentumGroves.Mobile.DTO;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Models;

namespace MomentumGroves.Mobile.ViewModels;

internal sealed partial class NutritionLibraryViewModel
{
    public bool Cloud => _provider.IsCloud;

    /// <summary>Compares full definitions including ordered ingredient values across deserialization and retries.</summary>
    /// <param name="original">Previous submitted or stored definition.</param>
    /// <param name="draft">Current definition.</param>
    /// <returns>Whether both describe the same library item.</returns>
    public static bool SameDefinition(object? original, object draft)
    {
        if (original is NutritionRecipe previous && draft is NutritionRecipe current)
        {
            return (previous with { Ingredients = null }) == (current with { Ingredients = null }) &&
                   (previous.Ingredients ?? []).SequenceEqual(current.Ingredients ?? []);
        }

        return Equals(original, draft);
    }

    /// <summary>Starts an independent source search without changing the open library cursor.</summary>
    /// <param name="kind">The source library.</param>
    /// <param name="query">Optional name fragment.</param>
    /// <returns>A browser for the active provider.</returns>
    public NutritionLibraryViewModel Sources(NutritionLibraryKind kind, string query)
    {
        var browser = new NutritionLibraryViewModel(_store, kind, _foods, _provider);
        browser.Reset(query);
        return browser;
    }

    /// <summary>Retains cloud links and snapshots pending food nutrition before PC acknowledgement.</summary>
    /// <param name="source">The selected food.</param>
    /// <returns>Initial ingredient measured per hundred source units.</returns>
    public static RecipeIngredient IngredientFrom(object source)
    {
        if (source is FoodDto local)
        {
            return new(null, local.Name, local.Unit, 100, local.Kcal, local.Protein, local.Carbs, local.Fat, local.Fiber)
            {
                LocalFoodId = local.Id
            };
        }

        var food = (NutritionFood)source;
        return new(food.Id, food.Name, food.Unit, 100, food.Kcal, food.Protein, food.Carbs, food.Fat, food.Fiber);
    }

    /// <summary>Checks and calculates a draft without persisting rounded presentation values.</summary>
    /// <param name="name">Recipe name.</param>
    /// <param name="weight">Optional finished weight in grams.</param>
    /// <param name="ingredients">Reviewed ingredients with nutrition per hundred units.</param>
    /// <returns>The complete recipe ready for preview or saving.</returns>
    /// <exception cref="ArgumentException">The recipe header or saved references are invalid.</exception>
    /// <exception cref="DataStoreException">A manual ingredient is invalid.</exception>
    public static NutritionRecipe PrepareRecipe(string name, double? weight, List<RecipeIngredient> ingredients)
    {
        RecipeNutrition.Validate(name, weight, ingredients.Select(item => item.FoodId));
        var localFoods = new HashSet<Guid>();
        var prepared = new List<RecipeIngredient>();
        foreach (var item in ingredients)
        {
            if (item.LocalFoodId is Guid localId && !localFoods.Add(localId))
            {
                throw new DataStoreException("Include each saved food only once.");
            }

            if (string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 200)
            {
                throw new DataStoreException("Enter a valid ingredient name.");
            }

            var values = NutrientValue.ResolveInput(new(item.Kcal, item.Protein, item.Carbs, item.Fat, item.Fiber));
            prepared.Add(item.FoodId.HasValue ? item : item with
            {
                Name = item.Name.Trim(), Kcal = values.Kcal, Protein = values.Protein, Carbs = values.Carbs,
                Fat = values.Fat, Fiber = values.Fiber
            });
        }

        return CalculateRecipe(new(0, name.Trim(), weight, null, null, null, null, null, null, prepared));
    }

    /// <summary>Prepares a measured serving using a selected food or a gram-based recipe.</summary>
    /// <param name="name">Serving name.</param>
    /// <param name="weight">Serving quantity in the source unit.</param>
    /// <param name="source">Reviewed food or recipe snapshot.</param>
    /// <returns>The unrounded serving definition.</returns>
    /// <exception cref="ArgumentException">The definition or resulting nutrition is invalid.</exception>
    /// <exception cref="DataStoreException">No compatible source was selected.</exception>
    public static NutritionServing PrepareServing(string name, double weight, object? source)
    {
        ServingRules.Validate(name, weight, source != null);
        var serving = new NutritionServing(0, name.Trim(), weight, null, null, null, null);
        if (source is NutritionRecipe recipe)
        {
            serving = RecipeServing(serving with { RecipeId = recipe.Id, SourceName = recipe.Name }, recipe);
            if (serving.Nutrition == null)
            {
                throw new DataStoreException("Choose a recipe with a weight in grams.");
            }

            return serving;
        }

        if (source is FoodDto pending)
        {
            source = Snapshot(0, pending);
        }

        if (source is NutritionFood { Unit: "g" or "ml" } food)
        {
            var values = ServingRules.Calculate(new(food.Kcal, food.Protein, food.Carbs, food.Fat, food.Fiber), 100, weight);
            return serving with
            {
                FoodId = food.Id, Unit = food.Unit, SourceName = food.Name,
                Nutrition = new(serving.Name, weight, values.Kcal, values.Protein, values.Carbs, values.Fat, values.Fiber, food.Unit)
            };
        }

        throw new DataStoreException("Select an available food or recipe.");
    }

    /// <summary>Resolves an existing serving source for recalculation at the original precision.</summary>
    /// <param name="serving">The current definition.</param>
    /// <returns>The source if it is still available.</returns>
    public async Task<object?> ServingSourceAsync(NutritionServing serving)
    {
        if (serving.RecipeId is long recipeId)
        {
            if (_foods is LocalFoodStore local)
            {
                return (await local.LibraryAsync(null)).Recipes.SingleOrDefault(recipe => recipe.Id == recipeId);
            }

            return await ReadRecipeAsync(_store!, recipeId, default);
        }

        if (serving.FoodId is long foodId && _store != null)
        {
            var foods = await _store.ReadFoodsAsync(foodId - 1, default);
            return foods.SingleOrDefault(food => food.Id == foodId);
        }

        return null;
    }

    /// <summary>Commits a reviewed definition or removes it from its owning provider.</summary>
    /// <param name="requestId">Stable creation identifier for the submitted draft.</param>
    /// <param name="original">The opened definition or null on creation.</param>
    /// <param name="draft">Prepared recipe or serving, or null on deletion.</param>
    /// <param name="source">Selected standalone food when attaching a pending serving.</param>
    /// <returns>Completion of the provider write.</returns>
    /// <exception cref="DataStoreException">The account or local snapshot is stale.</exception>
    public async Task ManageAsync(Guid requestId, object? original, object? draft, object? source = null)
    {
        if (!CurrentAccount || LocalFoodsChanged)
        {
            throw new DataStoreException("The library changed. Reopen it before saving.");
        }

        if (Cloud)
        {
            var store = _store ?? throw new DataStoreException("Reopen the Supabase library.");
            await store.ManageAsync(requestId, Kind, original, draft, () => CurrentAccount, source);
            return;
        }

        var local = _foods as LocalFoodStore ?? throw new DataStoreException("Reopen the standalone library.");
        var replacement = draft as NutritionServing;
        if (original is ValueTuple<FoodDto, ServingRequest> pending)
        {
            var (originalFood, originalServing) = pending;
            await local.ChangeServingAsync(originalFood, originalServing, source as FoodDto, replacement == null
                ? null
                : new ServingRequest(originalServing.Id, replacement.Name, replacement.Weight));
            return;
        }

        if (source is FoodDto food && replacement != null && original == null)
        {
            await local.SaveServingAsync(food, new ServingRequest(requestId, replacement.Name, replacement.Weight));
            return;
        }

        await local.LibraryAsync(library =>
        {
            if (!CurrentAccount || LocalFoodsChanged)
            {
                throw new DataStoreException("Refresh the changed library.");
            }

            if (Kind == NutritionLibraryKind.Recipes)
            {
                var existing = original as NutritionRecipe;
                if (existing != null && library.Recipes.RemoveAll(recipe => recipe.Id == existing.Id &&
                    SameDefinition(recipe, existing)) != 1)
                {
                    throw new DataStoreException("The recipe changed. Refresh the library.");
                }

                var saved = draft is NutritionRecipe recipeDraft
                    ? recipeDraft with { Id = existing?.Id ?? library.NextId++ }
                    : null;
                if (saved != null)
                {
                    library.Recipes.Add(saved);
                }

                if (existing != null)
                {
                    for (var index = 0; index < library.Servings.Count; index++)
                    {
                        var linked = library.Servings[index];
                        if (linked.RecipeId == existing.Id)
                        {
                            library.Servings[index] = RecipeServing(linked with
                            {
                                RecipeId = saved?.Id, SourceName = saved?.Name
                            }, saved);
                        }
                    }
                }

                return;
            }

            var previous = original as NutritionServing;
            if (previous != null && !library.Servings.Remove(previous))
            {
                throw new DataStoreException("The serving changed. Refresh the library.");
            }

            if (replacement != null)
            {
                var recipe = library.Recipes.SingleOrDefault(item => item.Id == replacement.RecipeId)
                             ?? throw new DataStoreException("Choose an available recipe.");
                var saved = PrepareServing(replacement.Name, replacement.Weight, recipe);
                library.Servings.Add(saved with { Id = previous?.Id ?? library.NextId++ });
            }
        });
    }

    /// <summary>Converts entered totals to the recipe basis while retaining unchanged original measurements.</summary>
    /// <param name="original">Manual ingredient before editing.</param>
    /// <param name="entered">Edited values expressed as totals for the entered amount.</param>
    /// <returns>Manual ingredient with unrounded nutrition per hundred units.</returns>
    /// <exception cref="DataStoreException">A measurement or nutrient is invalid.</exception>
    public static RecipeIngredient ManualIngredient(RecipeIngredient original, RecipeIngredient entered)
    {
        var sameBasis = original.Unit == entered.Unit && original.Amount == entered.Amount;
        return entered with
        {
            Kcal = ManualBasis(original.Kcal, entered.Kcal, entered.Amount, sameBasis),
            Protein = ManualBasis(original.Protein, entered.Protein, entered.Amount, sameBasis),
            Carbs = ManualBasis(original.Carbs, entered.Carbs, entered.Amount, sameBasis),
            Fat = ManualBasis(original.Fat, entered.Fat, entered.Amount, sameBasis),
            Fiber = ManualBasis(original.Fiber, entered.Fiber, entered.Amount, sameBasis)
        };
    }

    /// <summary>Skips a lossy inverse scaling step for an unchanged ingredient nutrient.</summary>
    /// <param name="previous">Original value per hundred units.</param>
    /// <param name="total">Entered total for the measured ingredient.</param>
    /// <param name="amount">Entered quantity.</param>
    /// <param name="sameBasis">Whether both unit and quantity are unchanged.</param>
    /// <returns>The unrounded value per hundred units.</returns>
    /// <exception cref="DataStoreException">The entered total cannot be scaled safely.</exception>
    private static double ManualBasis(double? previous, double? total, double amount, bool sameBasis)
    {
        if (sameBasis && previous.HasValue && total.HasValue && NutritionPortions.Scale(previous, amount, 100) == total)
        {
            return previous.Value;
        }

        return NutritionPortions.Scale(total ?? 0, 100, amount)
               ?? throw new DataStoreException("Check the amount and nutrition values.");
    }
}
