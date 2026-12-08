using MomentumGroves.Data;
using MomentumGroves.Models;
using MomentumGroves.Repositories;

namespace MomentumGroves.Service;

/// <summary>
/// Manages stored foods, recipes, and nutrition calculations.
/// </summary>
public sealed class FoodLibraryService
{
    private readonly FoodLibraryRepository _repository;

    /// <summary>
    /// Initializes the food and recipe database.
    /// </summary>
    /// <param name="environment">The environment containing the local database directory.</param>
    /// <param name="logger">The logger for library operations.</param>
    public FoodLibraryService(IWebHostEnvironment environment, ILogger<FoodLibraryService> logger)
        : this(PersonalDatabase.Local(environment), logger)
    {
    }

    /// <summary>
    /// Initializes the library with the configured SQLite or PostgreSQL database.
    /// </summary>
    /// <param name="database">The personal database for this application instance.</param>
    /// <param name="logger">The logger for library operations.</param>
    public FoodLibraryService(PersonalDatabase database, ILogger<FoodLibraryService> logger)
    {
        _repository = new FoodLibraryRepository(database, logger);
        try
        {
            database.InitializeLibrary();
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Could not initialize FoodLibraryService storage");
            throw;
        }
    }

    /// <summary>
    /// Finds saved foods by name.
    /// </summary>
    /// <param name="query">The optional food name fragment.</param>
    /// <param name="gramsOnly">Whether to include only foods measured in grams.</param>
    /// <returns>The matching foods in name order.</returns>
    public List<LibraryFood> Foods(string? query = null, bool gramsOnly = false)
    {
        return _repository.Foods(query, gramsOnly: gramsOnly);
    }

    /// <summary>
    /// Returns a page of saved foods, newest first, matching the entire library.
    /// </summary>
    /// <param name="query">The optional food name fragment.</param>
    /// <param name="page">The requested one-based page number.</param>
    /// <param name="pageSize">The requested items per page.</param>
    /// <returns>The matching page and pagination metadata.</returns>
    public object PagedFoods(string? query, int page, int pageSize)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 50);
        var (items, total) = _repository.PagedFoods(query, page, pageSize);
        return new { items, total, page, pageSize, hasMore = (long)page * pageSize < total };
    }

    /// <summary>
    /// Validates and saves a library food.
    /// </summary>
    /// <param name="id">The existing food ID or null to create a food.</param>
    /// <param name="food">The food details and nutrition values.</param>
    /// <param name="version">The version of the food originally loaded by the editor.</param>
    /// <returns>The ID of the saved food.</returns>
    public long SaveFood(long? id, SaveLibraryFood food, string? version = null)
    {
        if (food.Unit is not ("g" or "ml") || !HasValidFoodNutrition(food))
        {
            throw new ArgumentException("Invalid food details.");
        }

        return _repository.SaveFood(id, food, version);
    }

    /// <summary>
    /// Deletes a food that is unused by recipes.
    /// </summary>
    /// <param name="id">The ID of the food to delete.</param>
    /// <param name="version">The version of the food originally loaded by the editor.</param>
    public void DeleteFood(long id, string? version = null)
    {
        _repository.DeleteFood(id, version);
    }

    /// <summary>
    /// Returns saved recipes with nutrition totals calculated from their ingredients.
    /// </summary>
    /// <returns>The recipes in name order with nutrition totals.</returns>
    public List<LibraryRecipe> Recipes()
    {
        return Recipes(null);
    }

    /// <summary>
    /// Loads a page of recipes starting with the most recently created.
    /// </summary>
    /// <param name="page">The requested one-based page number.</param>
    /// <returns>Up to ten recipes and whether another page exists.</returns>
    public object PagedRecipes(int page)
    {
        const int pageSize = 10;
        var offset = (Math.Max(1L, page) - 1) * pageSize;
        var recipes = Recipes(null, offset, pageSize + 1);
        return new { items = recipes.Take(pageSize), hasMore = recipes.Count > pageSize };
    }

    /// <summary>
    /// Calculates recipe nutrition from stored ingredient amounts.
    /// </summary>
    /// <param name="recipeId">The optional exact recipe identifier.</param>
    /// <param name="offset">The number of newest recipes to skip, or null to retain name order.</param>
    /// <param name="limit">The maximum number of recipes to load.</param>
    /// <returns>The matching recipes and nutrition totals.</returns>
    private List<LibraryRecipe> Recipes(long? recipeId, long? offset = null, int limit = int.MaxValue)
    {
        var recipes = _repository.Recipes(recipeId, offset, limit);
        return recipes.Select(recipe =>
        {
            var (id, name, weight, createdUtc, items) = recipe;

            /// <summary>
            /// Calculates the known total for one nutrient across the recipe ingredients.
            /// </summary>
            /// <param name="selector">The function that selects one nutrient amount per ingredient.</param>
            /// <returns>The sum of known amounts for the nutrient, or null when all amounts are unknown.</returns>
            double? Total(Func<RecipeIngredientDetail, double?> selector)
            {
                return items.Any(x => selector(x).HasValue)
                    ? items.Sum(x => (selector(x) ?? 0) * x.Amount / 100)
                    : null;
            }

            return new LibraryRecipe(id, name, weight, items, Total(x => x.Kcal), Total(x => x.Protein),
                Total(x => x.Carbs), Total(x => x.Fat), Total(x => x.Fiber), createdUtc);
        }).ToList();
    }

    /// <summary>
    /// Validates and saves a recipe and its ingredients.
    /// </summary>
    /// <param name="id">The existing recipe ID or null to create a recipe.</param>
    /// <param name="recipe">The recipe details and ingredients.</param>
    /// <returns>The ID of the saved recipe.</returns>
    public long SaveRecipe(long? id, SaveRecipe recipe)
    {
        if (string.IsNullOrWhiteSpace(recipe.Name) || recipe.Name.Length > 200 ||
            recipe.FinishedWeight is double w && (!double.IsFinite(w) || w <= 0) ||
            recipe.Ingredients is null || recipe.Ingredients.Count == 0 ||
            recipe.Ingredients.Any(ingredient => !IsValidRecipeIngredient(ingredient)))
        {
            throw new ArgumentException("The recipe does not contain valid details.");
        }

        var savedFoodIds = recipe.Ingredients.Where(ingredient => ingredient.FoodId.HasValue)
            .Select(ingredient => ingredient.FoodId).ToArray();
        if (savedFoodIds.Distinct().Count() != savedFoodIds.Length)
        {
            throw new ArgumentException("The recipe does not contain valid details.");
        }

        return _repository.SaveRecipe(id, recipe);
    }

    /// <summary>
    /// Checks that an ingredient supplies a positive amount and exactly one valid nutrition source.
    /// </summary>
    /// <param name="ingredient">The submitted ingredient to validate.</param>
    /// <returns>True when the ingredient can be saved.</returns>
    private static bool IsValidRecipeIngredient(RecipeIngredientInput? ingredient)
    {
        if (ingredient is null || !double.IsFinite(ingredient.Amount) || ingredient.Amount <= 0)
        {
            return false;
        }

        if (ingredient.ManualFood is not { } food)
        {
            return ingredient.FoodId is > 0;
        }

        return ingredient.FoodId is null && food.Unit is ("g" or "ml" or "pc") && HasValidFoodNutrition(food);
    }

    /// <summary>
    /// Validates a food name and its numeric nutrition values.
    /// </summary>
    /// <param name="food">The food details to validate.</param>
    /// <returns>True when the name and nutrition values are valid.</returns>
    private static bool HasValidFoodNutrition(SaveLibraryFood food)
    {
        return !string.IsNullOrWhiteSpace(food.Name) && food.Name.Length <= 200 &&
            new[] { food.Kcal, food.Protein, food.Carbs, food.Fat, food.Fiber ?? 0 }.All(x => double.IsFinite(x) && x >= 0);
    }

    /// <summary>
    /// Deletes a recipe and its ingredients.
    /// </summary>
    /// <param name="id">The ID of the recipe to delete.</param>
    public void DeleteRecipe(long id)
    {
        _repository.DeleteRecipe(id);
    }

    /// <summary>
    /// Searches saved serving definitions by name.
    /// </summary>
    /// <param name="query">The optional name fragment.</param>
    /// <returns>The matching definitions.</returns>
    public List<LibraryServing> Servings(string? query)
    {
        return _repository.Servings(query);
    }

    /// <summary>
    /// Calculates one serving using the current library source.
    /// </summary>
    /// <param name="id">The serving identifier.</param>
    /// <returns>Current nutrition for one serving.</returns>
    /// <exception cref="KeyNotFoundException">The serving definition no longer exists.</exception>
    /// <exception cref="ArgumentException">The source is unavailable or cannot be measured in grams.</exception>
    public ServingNutrition GetServingNutrition(long id)
    {
        var serving = _repository.Servings(id: id).SingleOrDefault() ??
                      throw new KeyNotFoundException("The serving was not found.");
        return CalculateServing(new SaveServing(serving.Name, serving.Weight, serving.FoodId, serving.RecipeId));
    }

    /// <summary>
    /// Validates a serving and calculates its nutrition from the selected source.
    /// </summary>
    /// <param name="serving">The name, weight, and source to validate.</param>
    /// <returns>Current nutrition for one serving.</returns>
    /// <exception cref="ArgumentException">The definition or its source cannot represent a fixed weight in grams.</exception>
    private ServingNutrition CalculateServing(SaveServing serving)
    {
        if (string.IsNullOrWhiteSpace(serving.Name) || serving.Name.Length > 200 ||
            !double.IsFinite(serving.Weight) || serving.Weight <= 0 ||
            serving.FoodId.HasValue == serving.RecipeId.HasValue)
        {
            throw new ArgumentException("Enter a serving name, a positive weight in grams, and one available source.");
        }

        if (serving.FoodId is long foodId && _repository.Foods(id: foodId).SingleOrDefault() is { Unit: "g" } food)
        {
            return Scale(serving, 100, food.Kcal, food.Protein, food.Carbs, food.Fat, food.Fiber);
        }

        if (serving.RecipeId is long recipeId && Recipes(recipeId).SingleOrDefault() is
                { MealWeightInGrams: > 0, Ingredients.Count: > 0 } recipe)
        {
            return Scale(serving, recipe.MealWeightInGrams.Value, recipe.Kcal ?? 0, recipe.Protein ?? 0,
                recipe.Carbs ?? 0, recipe.Fat ?? 0, recipe.Fiber);
        }

        throw new ArgumentException("Choose an available ingredient or recipe with a weight in grams.");
    }

    /// <summary>
    /// Scales the source's nutrition from its reference weight to one serving.
    /// </summary>
    /// <param name="serving">The requested serving definition.</param>
    /// <param name="referenceWeight">The weight represented by the source nutrition.</param>
    /// <param name="kcal">The source calories.</param>
    /// <param name="protein">The source protein.</param>
    /// <param name="carbs">The source carbohydrates.</param>
    /// <param name="fat">The source fat.</param>
    /// <param name="fiber">The source fibre, if known.</param>
    /// <returns>The scaled nutrition.</returns>
    private static ServingNutrition Scale(SaveServing serving, double referenceWeight, double kcal, double protein,
        double carbs, double fat, double? fiber)
    {
        if (!double.IsFinite(referenceWeight) || referenceWeight <= 0)
        {
            throw new ArgumentException("The selected source must have a valid weight in grams.");
        }

        var ratio = serving.Weight / referenceWeight;
        var result = new ServingNutrition(serving.Name.Trim(), serving.Weight, kcal * ratio, protein * ratio,
            carbs * ratio, fat * ratio, fiber * ratio);
        if (!double.IsFinite(result.Kcal) || !double.IsFinite(result.Protein) || !double.IsFinite(result.Carbs) ||
            !double.IsFinite(result.Fat) || result.Fiber is double fibre && !double.IsFinite(fibre))
        {
            throw new ArgumentException("The weight produces nutrition values outside the supported range.");
        }

        return result;
    }

    /// <summary>
    /// Validates and stores a serving while retaining only its definition.
    /// </summary>
    /// <param name="id">The existing identifier, or null for a new serving.</param>
    /// <param name="serving">The submitted definition.</param>
    /// <returns>The saved serving identifier.</returns>
    public long SaveServing(long? id, SaveServing serving)
    {
        CalculateServing(serving);
        return _repository.SaveServing(id, serving);
    }

    /// <summary>
    /// Deletes the saved serving definition.
    /// </summary>
    /// <param name="id">The serving identifier.</param>
    public void DeleteServing(long id)
    {
        _repository.DeleteServing(id);
    }
}