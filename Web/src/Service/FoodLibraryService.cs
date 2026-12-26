using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Core.Nutrition;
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
    /// Validates and saves a library food with omitted nutrition resolved to zero.
    /// </summary>
    /// <param name="id">The existing food ID or null to create a food.</param>
    /// <param name="food">The food details and nutrition values.</param>
    /// <param name="version">The version of the food originally loaded by the editor.</param>
    /// <returns>The ID of the saved food.</returns>
    /// <exception cref="ArgumentException">The name, unit or nutrition values are invalid.</exception>
    public long SaveFood(long? id, SaveLibraryFood food, string? version = null)
    {
        food = ResolveFoodInput(food);
        if (!HasValidFoodNutrition(food))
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
    /// <param name="query">The optional recipe name fragment.</param>
    /// <returns>Matching recipes and whether another page exists.</returns>
    public object PagedRecipes(int page, string? query = null)
    {
        return ReadPage(page, (offset, limit) => Recipes(null, offset, limit, query), recipe => recipe.Id);
    }

    /// <summary>Reads one extra matching row to determine whether the list can expand.</summary>
    /// <typeparam name="TEntry">The type of library entry.</typeparam>
    /// <param name="page">The requested one-based page number.</param>
    /// <param name="read">Loads ordered matches at the specified offset and limit.</param>
    /// <param name="id">Identifies the expected first row of the next page to detect shifted results.</param>
    /// <returns>The display rows, continuation flag and next matching identifier when available.</returns>
    private static object ReadPage<TEntry>(int page, Func<long, int, List<TEntry>> read, Func<TEntry, long> id)
    {
        const int size = FoodLibraryRules.PageSize;
        var offset = (Math.Max(1L, page) - 1) * size;
        var rows = read(offset, size + 1);
        long? nextId = rows.Count > size ? id(rows[size]) : null;
        return new { items = rows.Take(size), hasMore = nextId.HasValue, nextId };
    }

    /// <summary>
    /// Calculates recipe nutrition from stored ingredient amounts.
    /// </summary>
    /// <param name="recipeId">The optional exact recipe identifier.</param>
    /// <param name="offset">The number of newest recipes to skip, or null to retain name order.</param>
    /// <param name="limit">The maximum number of recipes to load.</param>
    /// <param name="query">The optional recipe name fragment.</param>
    /// <returns>The matching recipes and nutrition totals.</returns>
    private List<LibraryRecipe> Recipes(long? recipeId, long? offset = null, int limit = int.MaxValue, string? query = null)
    {
        var recipes = _repository.Recipes(recipeId, offset, limit, query);
        return recipes.Select(recipe =>
        {
            var (id, name, weight, createdUtc, items) = recipe;

            var totals = RecipeNutrition.Calculate(items.Select(item => (item.Amount,
                new Nutrients(item.Kcal, item.Protein, item.Carbs, item.Fat, item.Fiber))));
            return new LibraryRecipe(id, name, weight, items, totals.Kcal, totals.Protein, totals.Carbs, totals.Fat,
                totals.Fiber, createdUtc);
        }).ToList();
    }

    /// <summary>
    /// Validates and saves a recipe and its ingredients.
    /// </summary>
    /// <param name="id">The existing recipe ID or null to create a recipe.</param>
    /// <param name="recipe">The recipe details and ingredients.</param>
    /// <returns>The ID of the saved recipe.</returns>
    /// <exception cref="ArgumentException">The recipe or an ingredient is invalid.</exception>
    public long SaveRecipe(long? id, SaveRecipe recipe)
    {
        if (string.IsNullOrWhiteSpace(recipe.Name) || recipe.Name.Length > 200 ||
            recipe.FinishedWeight is double finishedWeight && !NutritionPortions.IsPositive(finishedWeight) ||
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

        var ingredients = recipe.Ingredients.Select(ingredient => ingredient.ManualFood is { } manual
            ? ingredient with { ManualFood = ResolveFoodInput(manual) }
            : ingredient).ToList();
        return _repository.SaveRecipe(id, recipe with { Ingredients = ingredients });
    }

    /// <summary>
    /// Checks that an ingredient supplies a positive amount and exactly one valid nutrition source.
    /// </summary>
    /// <param name="ingredient">The submitted ingredient to validate.</param>
    /// <returns>True when the ingredient can be saved.</returns>
    private static bool IsValidRecipeIngredient(RecipeIngredientInput? ingredient)
    {
        if (ingredient is null || !NutritionPortions.IsPositive(ingredient.Amount))
        {
            return false;
        }

        if (ingredient.ManualFood is not { } food)
        {
            return ingredient.FoodId is > 0;
        }

        return ingredient.FoodId is null && HasValidFoodNutrition(food, allowPieces: true);
    }

    /// <summary>Applies input defaults only to explicit library writes.</summary>
    /// <param name="food">The submitted food or manual ingredient.</param>
    /// <returns>The draft with its missing fibre resolved. Other fields already default to zero on binding.</returns>
    private static SaveLibraryFood ResolveFoodInput(SaveLibraryFood food)
    {
        var values = NutrientValue.ResolveInput(new(food.Kcal, food.Protein, food.Carbs, food.Fat, food.Fiber));
        return food with { Fiber = values.Fiber };
    }

    /// <summary>Checks the food name and its measured nutrition basis.</summary>
    /// <param name="food">The food details to validate.</param>
    /// <param name="allowPieces">Whether the input represents a manual recipe ingredient.</param>
    /// <returns>True when the name, unit and nutrition are valid.</returns>
    private static bool HasValidFoodNutrition(SaveLibraryFood food, bool allowPieces = false)
    {
        var values = new Nutrients(food.Kcal, food.Protein, food.Carbs, food.Fat, food.Fiber);
        return !string.IsNullOrWhiteSpace(food.Name) && food.Name.Length <= 200 &&
               (allowPieces && food.Unit == "pc"
                   ? NutrientValue.IsValid(values)
                   : NutrientValue.IsValidFood(food.Unit, values));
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

    /// <summary>Loads matching saved servings in name and identifier order.</summary>
    /// <param name="page">The requested one-based page number.</param>
    /// <param name="query">The optional serving name fragment.</param>
    /// <returns>Matching definitions and whether another page exists.</returns>
    public object PagedServings(int page, string? query = null)
    {
        return ReadPage(page, (offset, limit) => _repository.Servings(query, offset: offset, limit: limit),
            serving => serving.Id);
    }

    /// <summary>
    /// Calculates one serving using the current library source.
    /// </summary>
    /// <param name="id">The serving identifier.</param>
    /// <returns>Current nutrition for one serving.</returns>
    /// <exception cref="KeyNotFoundException">The serving definition no longer exists.</exception>
    /// <exception cref="ArgumentException">The source is unavailable or has no supported unit.</exception>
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
    /// <exception cref="ArgumentException">The definition or its source cannot represent a fixed quantity.</exception>
    private ServingNutrition CalculateServing(SaveServing serving)
    {
        ServingRules.Validate(serving.Name, serving.Weight, serving.FoodId.HasValue != serving.RecipeId.HasValue);

        if (serving.FoodId is long foodId && _repository.Foods(id: foodId).SingleOrDefault() is { Unit: "g" or "ml" } food)
        {
            return Scale(serving, 100, food.Kcal, food.Protein, food.Carbs, food.Fat, food.Fiber) with { Unit = food.Unit };
        }

        if (serving.RecipeId is long recipeId && Recipes(recipeId).SingleOrDefault() is
                { MealWeightInGrams: > 0, Ingredients.Count: > 0 } recipe)
        {
            return Scale(serving, recipe.MealWeightInGrams.Value, recipe.Kcal ?? 0, recipe.Protein ?? 0,
                recipe.Carbs ?? 0, recipe.Fat ?? 0, recipe.Fiber);
        }

        throw new ArgumentException("Choose a food in g or ml, or a recipe with a weight in grams.");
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
    /// <returns>Unrounded serving nutrition.</returns>
    /// <exception cref="ArgumentException">The serving cannot be scaled from its source.</exception>
    private static ServingNutrition Scale(SaveServing serving, double referenceWeight, double kcal, double protein,
        double carbs, double fat, double? fiber)
    {
        var nutrients = ServingRules.Calculate(new Nutrients(kcal, protein, carbs, fat, fiber), referenceWeight,
            serving.Weight);
        return new ServingNutrition(serving.Name.Trim(), serving.Weight, nutrients.Kcal!.Value,
            nutrients.Protein!.Value, nutrients.Carbs!.Value, nutrients.Fat!.Value, nutrients.Fiber);
    }

    /// <summary>
    /// Validates and stores a serving while retaining only its definition.
    /// </summary>
    /// <param name="id">The existing identifier, or null for a new serving.</param>
    /// <param name="serving">The submitted definition.</param>
    /// <returns>The saved serving identifier.</returns>
    public long SaveServing(long? id, SaveServing serving)
    {
        var source = CalculateServing(serving);
        if (source.Unit != serving.Unit)
        {
            throw new ArgumentException("The source unit changed. Select the source again.");
        }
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
