using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using MomentumGroves.Controllers;
using MomentumGroves.Models;
using MomentumGroves.Service;
using MomentumGroves.Tests.Services;

namespace MomentumGroves.Tests.Controllers;

[TestFixture]
public sealed class FoodLibraryControllerTests : DatabaseServiceTests
{
    private FoodLibraryService _service = null!;
    private FoodLibraryController _controller = null!;
    private static readonly SaveLibraryFood Apple = new("Apple", "g", 52, 1, 14, 0, 3);

    /// <summary>
    /// Creates a library and controller backed by isolated SQLite storage.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        _service = new FoodLibraryService(Environment, NullLogger<FoodLibraryService>.Instance);
        _controller = new FoodLibraryController(_service);
    }

    /// <summary>Checks that nutrition edits reach linked servings and rejected unit changes leave the source intact.</summary>
    /// <param name="unit">The original food and serving unit.</param>
    /// <param name="replacement">The incompatible unit requested for the linked food.</param>
    [TestCase("g", "ml")]
    [TestCase("ml", "g")]
    public void UpdateFood_WithServing_RefreshesNutritionAndProtectsUnit(string unit, string replacement)
    {
        var food = Apple with { Unit = unit };
        var foodId = _service.SaveFood(null, food);
        var servingId = _service.SaveServing(null, new SaveServing("Snack", 50, foodId, null, unit));

        Assert.That(_controller.UpdateFood(foodId, food with { Kcal = 80 }, null), Is.TypeOf<OkObjectResult>());
        Assert.That(_service.GetServingNutrition(servingId).Kcal, Is.EqualTo(40));
        Assert.That(_controller.UpdateFood(foodId, food with { Unit = replacement }, null), Is.TypeOf<BadRequestObjectResult>());

        var serving = _service.GetServingNutrition(servingId);
        Assert.That(serving.Unit, Is.EqualTo(unit));
        Assert.That(serving.Kcal, Is.EqualTo(40));
    }

    /// <summary>
    /// Disposes the MVC controller after the case.
    /// </summary>
    [TearDown]
    public void TearDown()
    {
        _controller.Dispose();
    }

    /// <summary>
    /// Checks that valid food requests persist edits and return filtered and paged results.
    /// </summary>
    [Test]
    public void Foods_CreateUpdateListAndRemove_RoundTripsFood()
    {
        Assert.That(_controller.Foods(), Is.TypeOf<ViewResult>());
        Assert.That(_controller.CreateFood(Apple), Is.TypeOf<OkObjectResult>());
        var id = _service.Foods().Single().Id;
        Assert.That(_controller.UpdateFood(id, Apple with { Name = "Pear" }, null), Is.TypeOf<OkObjectResult>());

        var results = (List<LibraryFood>)((OkObjectResult)_controller.ListFoods("pea", true)).Value!;
        Assert.That(results.Single().Name, Is.EqualTo("Pear"));
        var page = JsonSerializer.SerializeToElement(((OkObjectResult)_controller.ListPagedFoods("pea")).Value);
        Assert.That(page.GetProperty("items").GetArrayLength(), Is.EqualTo(1));
        Assert.That(_controller.RemoveFood(id, null), Is.TypeOf<NoContentResult>());
        Assert.That(_service.Foods(), Is.Empty);
    }

    /// <summary>
    /// Checks null bodies, invalid model state, and service validation for each mutation.
    /// </summary>
    /// <param name="scenario">The invalid request variant.</param>
    [TestCase("missing body")]
    [TestCase("invalid model")]
    [TestCase("invalid details")]
    public void Mutations_InvalidInput_ReturnsBadRequest(string scenario)
    {
        if (scenario == "invalid model")
        {
            _controller.ModelState.AddModelError("body", "Invalid request");
        }

        var food = scenario == "missing body" ? null : Apple with { Name = "" };
        var recipe = scenario == "missing body" ? null : new SaveRecipe("", 100, []);
        var serving = scenario == "missing body" ? null : new SaveServing("", 0, null, null);

        Assert.That(_controller.CreateFood(food), Is.TypeOf<BadRequestObjectResult>());
        Assert.That(_controller.UpdateFood(1, food, null), Is.TypeOf<BadRequestObjectResult>());
        Assert.That(_controller.CreateRecipe(recipe), Is.TypeOf<BadRequestObjectResult>());
        Assert.That(_controller.UpdateRecipe(1, recipe), Is.TypeOf<BadRequestObjectResult>());
        Assert.That(_controller.CreateServing(serving), Is.TypeOf<BadRequestObjectResult>());
        Assert.That(_controller.UpdateServing(1, serving), Is.TypeOf<BadRequestObjectResult>());
    }

    /// <summary>
    /// Checks that missing record updates and serving nutrition requests return 404.
    /// </summary>
    [Test]
    public void Updates_UnknownIds_ReturnNotFound()
    {
        var foodId = _service.SaveFood(null, Apple);

        Assert.That(_controller.UpdateFood(999, Apple, null), Is.TypeOf<NotFoundResult>());
        Assert.That(_controller.UpdateRecipe(999, new("Recipe", 100, [new(foodId, 50)])), Is.TypeOf<NotFoundResult>());
        Assert.That(_controller.UpdateServing(999, new("Serving", 40, foodId, null)),
            Is.TypeOf<NotFoundObjectResult>());
        Assert.That(_controller.ServingNutrition(999), Is.TypeOf<NotFoundObjectResult>());
    }

    /// <summary>
    /// Checks that deleting a food used in a recipe returns a conflict and retains the food.
    /// </summary>
    [Test]
    public void RemoveFood_UsedByRecipe_ReturnsConflictAndRetainsFood()
    {
        var foodId = _service.SaveFood(null, Apple);
        _service.SaveRecipe(null, new("Recipe", 100, [new(foodId, 50)]));

        Assert.That(_controller.RemoveFood(foodId, null), Is.TypeOf<ConflictObjectResult>());
        Assert.That(_service.Foods().Single().Id, Is.EqualTo(foodId));
    }

    /// <summary>
    /// Checks that creating, updating, listing and removing recipes use the saved library.
    /// </summary>
    [Test]
    public void Recipes_CreateUpdateListAndRemove_RoundTripsRecipe()
    {
        Assert.That(_controller.Recipes(), Is.TypeOf<ViewResult>());
        var foodId = _service.SaveFood(null, Apple);
        var recipe = new SaveRecipe("Snack", 100, [new(foodId, 50)]);
        Assert.That(_controller.CreateRecipe(recipe), Is.TypeOf<OkObjectResult>());
        var id = _service.Recipes().Single().Id;
        Assert.That(_controller.UpdateRecipe(id, recipe with { Name = "Breakfast" }), Is.TypeOf<OkObjectResult>());

        var recipes = (List<LibraryRecipe>)((OkObjectResult)_controller.ListRecipes()).Value!;
        Assert.That(recipes.Single().Name, Is.EqualTo("Breakfast"));
        var page = JsonSerializer.SerializeToElement(((OkObjectResult)_controller.ListPagedRecipes()).Value);
        Assert.That(page.GetProperty("items").GetArrayLength(), Is.EqualTo(1));
        Assert.That(page.GetProperty("hasMore").GetBoolean(), Is.False);
        Assert.That(_controller.RemoveRecipe(id), Is.TypeOf<NoContentResult>());
        Assert.That(_service.Recipes(), Is.Empty);
    }

    /// <summary>
    /// Checks serving lifecycle, search filtering and the response when its source becomes unsuitable.
    /// </summary>
    [Test]
    public void Servings_CreateUpdateAndList_UsesCurrentSourceNutrition()
    {
        Assert.That(_controller.Servings(), Is.TypeOf<ViewResult>());
        var foodId = _service.SaveFood(null, Apple);
        var serving = new SaveServing("Snack", 25, foodId, null);
        Assert.That(_controller.CreateServing(serving), Is.TypeOf<OkObjectResult>());
        var id = _service.Servings(null).Single().Id;
        Assert.That(_controller.UpdateServing(id, serving with { Weight = 50 }), Is.TypeOf<OkObjectResult>());

        var results = (List<LibraryServing>)((OkObjectResult)_controller.ListServings("nac")).Value!;
        Assert.That(results.Single().Weight, Is.EqualTo(50));
        var nutrition = (ServingNutrition)((OkObjectResult)_controller.ServingNutrition(id)).Value!;
        Assert.That(nutrition.Kcal, Is.EqualTo(26));

        Assert.That(_controller.RemoveFood(foodId, null), Is.TypeOf<NoContentResult>());
        Assert.That(_controller.ServingNutrition(id), Is.TypeOf<BadRequestObjectResult>());
        Assert.That(_controller.RemoveServing(id), Is.TypeOf<NoContentResult>());
        Assert.That(_service.Servings(null), Is.Empty);
    }

    /// <summary>Checks filtered name ordering, continuation identity and the final short page for servings.</summary>
    [Test]
    public void ServingPagesPreserveFilteredOrderAndRejectIncompatibleEdits()
    {
        var foodId = _service.SaveFood(null, Apple);
        var expected = new List<long>();
        for (var index = 11; index >= 1; index--)
        {
            expected.Insert(0, _service.SaveServing(null, new($"Bowl {index:00}", 25, foodId, null)));
        }

        _service.SaveServing(null, new("Bag", 10, foodId, null));
        var first = JsonSerializer.SerializeToElement(((OkObjectResult)_controller.ListPagedServings(1, "Bowl")).Value);
        var second = JsonSerializer.SerializeToElement(((OkObjectResult)_controller.ListPagedServings(2, "Bowl")).Value);
        Assert.That(first.GetProperty("items").EnumerateArray().Select(row => row.GetProperty("Id").GetInt64()),
            Is.EqualTo(expected.Take(10)));
        Assert.That(first.GetProperty("hasMore").GetBoolean(), Is.True);
        Assert.That(first.GetProperty("nextId").GetInt64(), Is.EqualTo(expected.Last()));
        Assert.That(second.GetProperty("items").EnumerateArray().Single().GetProperty("Id").GetInt64(), Is.EqualTo(expected.Last()));
        Assert.That(second.GetProperty("hasMore").GetBoolean(), Is.False);
        Assert.That(second.GetProperty("nextId").ValueKind, Is.EqualTo(JsonValueKind.Null));
        var invalid = new SaveServing("Changed", 50, foodId, null, "ml");
        Assert.That(_controller.UpdateServing(expected.Last(), invalid), Is.TypeOf<BadRequestObjectResult>());
        Assert.That(_service.GetServingNutrition(expected.Last()).Kcal, Is.EqualTo(13));
    }
}
