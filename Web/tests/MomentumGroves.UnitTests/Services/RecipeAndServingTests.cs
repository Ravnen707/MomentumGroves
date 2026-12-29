using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using MomentumGroves.Models;
using MomentumGroves.Service;

namespace MomentumGroves.Tests.Services;

[TestFixture]
public sealed class RecipeAndServingTests : DatabaseServiceTests
{
    private FoodLibraryService _service = null!;
    private static readonly SaveLibraryFood ManualFood = new("Manual food", "g", 200, 8, 10, 4, null);

    /// <summary>
    /// Creates a food library with a fresh SQLite database.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        _service = new FoodLibraryService(Environment, NullLogger<FoodLibraryService>.Instance);
    }

    /// <summary>
    /// Checks that recipe paging clamps the page number and reports one additional page.
    /// </summary>
    [Test]
    public void PagedRecipes_ElevenRecipes_ReturnsNewestTenThenRemainder()
    {
        var ids = Enumerable.Range(1, 11)
            .Select(index => _service.SaveRecipe(null, new($"Recipe {index:D2}", null, [new(null, 50, ManualFood)])))
            .ToArray();

        var first = JsonSerializer.SerializeToElement(_service.PagedRecipes(0));
        var second = JsonSerializer.SerializeToElement(_service.PagedRecipes(2));
        var beyond = JsonSerializer.SerializeToElement(_service.PagedRecipes(int.MaxValue));

        Assert.That(first.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("Id").GetInt64()),
            Is.EqualTo(ids.Reverse().Take(10)));
        Assert.That(first.GetProperty("hasMore").GetBoolean(), Is.True);
        Assert.That(second.GetProperty("items").EnumerateArray().Single().GetProperty("Id").GetInt64(),
            Is.EqualTo(ids[0]));
        Assert.That(second.GetProperty("hasMore").GetBoolean(), Is.False);
        Assert.That(beyond.GetProperty("items").GetArrayLength(), Is.Zero);
    }

    /// <summary>
    /// Checks that manual ingredients keep their unit and nutrition and scale to the serving weight with a known zero for blank fibre.
    /// </summary>
    /// <param name="unit">The unit used by the manual ingredient.</param>
    [TestCase("g")]
    [TestCase("ml")]
    [TestCase("pc")]
    public void SaveServing_RecipeWithManualIngredient_ScalesNutritionAndResolvesBlankFiber(string unit)
    {
        var recipe = _service.SaveRecipe(null, new("Recipe", 100, [new(null, 50, ManualFood with { Unit = unit })]));
        var id = _service.SaveServing(null, new("  Snack  ", 25, null, recipe));

        var serving = _service.GetServingNutrition(id);

        Assert.That(serving.Name, Is.EqualTo("Snack"));
        Assert.That(serving.Kcal, Is.EqualTo(25));
        Assert.That(serving.Protein, Is.EqualTo(1));
        Assert.That(serving.Fiber, Is.Zero);
        Assert.That(_service.Recipes().Single().Ingredients.Single().Unit, Is.EqualTo(unit));
    }

    /// <summary>
    /// Checks that ambiguous and invalid manual ingredients cannot be persisted.
    /// </summary>
    /// <param name="scenario">The invalid ingredient variant.</param>
    [TestCase("both sources")]
    [TestCase("invalid unit")]
    [TestCase("blank name")]
    [TestCase("long name")]
    [TestCase("negative nutrient")]
    [TestCase("nonfinite nutrient")]
    public void SaveRecipe_InvalidManualIngredient_RejectsRecipe(string scenario)
    {
        var ingredient = scenario switch
        {
            "both sources" => new RecipeIngredientInput(1, 20, ManualFood),
            "invalid unit" => new(null, 20, ManualFood with { Unit = "cups" }),
            "blank name" => new(null, 20, ManualFood with { Name = " " }),
            "long name" => new(null, 20, ManualFood with { Name = new string('x', 201) }),
            "negative nutrient" => new(null, 20, ManualFood with { Fiber = -1 }),
            "nonfinite nutrient" => new(null, 20, ManualFood with { Protein = double.PositiveInfinity }),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };

        Assert.Throws<ArgumentException>(() => _service.SaveRecipe(null, new("Recipe", null, [ingredient])));
        Assert.That(_service.Recipes(), Is.Empty);
    }

    /// <summary>
    /// Checks serving validation for input boundaries and unavailable sources.
    /// </summary>
    /// <param name="scenario">The invalid serving definition.</param>
    [TestCase("blank name")]
    [TestCase("long name")]
    [TestCase("zero weight")]
    [TestCase("nonfinite weight")]
    [TestCase("both sources")]
    [TestCase("no source")]
    [TestCase("missing recipe")]
    [TestCase("inferred non-gram recipe")]
    [TestCase("overflow")]
    public void SaveServing_InvalidDefinition_RejectsWithoutWriting(string scenario)
    {
        var foodId = _service.SaveFood(null, ManualFood);
        var recipeId = _service.SaveRecipe(null, new("Recipe", null, [new(null, 50, ManualFood with { Unit = "ml" })]));
        var valid = new SaveServing("Snack", 50, foodId, null);
        var serving = scenario switch
        {
            "blank name" => valid with { Name = " " },
            "long name" => valid with { Name = new string('x', 201) },
            "zero weight" => valid with { Weight = 0 },
            "nonfinite weight" => valid with { Weight = double.NaN },
            "both sources" => valid with { RecipeId = recipeId },
            "no source" => valid with { FoodId = null },
            "missing recipe" => valid with { FoodId = null, RecipeId = long.MaxValue },
            "inferred non-gram recipe" => valid with { FoodId = null, RecipeId = recipeId },
            "overflow" => valid with { Weight = double.MaxValue },
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };

        Assert.Throws<ArgumentException>(() => _service.SaveServing(null, serving));
        Assert.That(_service.Servings(null), Is.Empty);
    }

    /// <summary>Checks SQLite precision and that serving references resolve against the latest recipe yield.</summary>
    [Test]
    public void RecipeServingPreservesPrecisionAndRequiresMeasuredYieldForVolume()
    {
        var ingredient = new RecipeIngredientInput(null, 100, ManualFood with { Unit = "ml", Kcal = 12.34 });
        var recipe = _service.SaveRecipe(null, new("Soup", null, [ingredient]));
        Assert.Throws<ArgumentException>(() => _service.SaveServing(null, new("Cup", 10, null, recipe)));
        _service.SaveRecipe(recipe, new("Soup", 100, [ingredient]));
        var serving = _service.SaveServing(null, new("Cup", 10, null, recipe));
        Assert.That(_service.GetServingNutrition(serving).Kcal, Is.EqualTo(1.234).Within(1e-12));
        _service.SaveRecipe(recipe, new("Soup", 200, [ingredient]));
        Assert.That(_service.GetServingNutrition(serving).Kcal, Is.EqualTo(0.617).Within(1e-12));
        _service.DeleteRecipe(recipe);
        Assert.Throws<ArgumentException>(() => _service.GetServingNutrition(serving));
    }
}
