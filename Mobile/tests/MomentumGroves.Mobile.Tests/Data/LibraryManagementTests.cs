using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Data.Local;
using MomentumGroves.Mobile.DTO;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.ViewModels;
using MomentumGroves.Mobile.Tests.Infrastructure;
using MomentumGroves.Models;

namespace MomentumGroves.Mobile.Tests.Data;

[TestFixture]
public class LibraryManagementTests
{
    private DirectoryInfo _directory = null!;
    private LocalFoodStore _store = null!;
    private DataProvider _provider = null!;

    /// <summary>Isolates each pending transfer and retained library from the device and other cases.</summary>
    [SetUp]
    public void CreateStorage()
    {
        _directory = Directory.CreateTempSubdirectory();
        _store = new LocalFoodStore(_directory.FullName);
        _provider = new DataProvider(false);
    }

    /// <summary>Removes only the disposable library created for this case.</summary>
    [TearDown]
    public void RemoveStorage()
    {
        _directory.Delete(recursive: true);
    }

    /// <summary>Verifies the retained recipe graph, independent transfer lifecycle and historical diary basis.</summary>
    /// <returns>Completion of persistence, edit and deletion checks.</returns>
    [Test]
    public async Task AcknowledgementRetainsRecipeAndRecalculatesOnlyFutureServings()
    {
        var food = new FoodDto { Name = "Oats", Kcal = 12.34 };
        await _store.SaveAsync(food);
        await _store.SaveServingAsync(food, new ServingRequest(Guid.NewGuid(), "Pending scoop", 10));
        var batch = (await _store.GetFoodsAsync()).ToArray();
        var ingredient = NutritionLibraryViewModel.IngredientFrom(batch.Single());
        var recipe = NutritionLibraryViewModel.PrepareRecipe("Porridge", null, [ingredient]);
        var recipes = new NutritionLibraryViewModel(null, NutritionLibraryKind.Recipes, _store, _provider);
        await recipes.ManageAsync(Guid.NewGuid(), null, recipe);
        var saved = (await _store.LibraryAsync(null)).Recipes.Single();
        var servings = new NutritionLibraryViewModel(null, NutritionLibraryKind.Servings, _store, _provider);
        await servings.ManageAsync(Guid.NewGuid(), null, NutritionLibraryViewModel.PrepareServing("Bowl", 10, saved));

        await _store.AcknowledgeAsync(batch);
        var reopened = new LocalFoodStore(_directory.FullName);
        Assert.That(await reopened.GetFoodsAsync(), Is.Empty);
        var library = await reopened.LibraryAsync(null);
        var original = library.Recipes.Single();
        var portion = library.Servings.Single();
        Assert.That(original.Ingredients!.Single().LocalFoodId, Is.EqualTo(food.Id));
        Assert.That(portion.RecipeId, Is.EqualTo(original.Id));
        Assert.That(portion.Nutrition!.Kcal, Is.EqualTo(1.234).Within(1e-12));
        var snapshot = DiaryPortions.Create(new DateOnly(2026, 6, 15), false, portion);

        recipes = new NutritionLibraryViewModel(null, NutritionLibraryKind.Recipes, reopened, _provider);
        var revised = NutritionLibraryViewModel.PrepareRecipe("Cooked", 200, original.Ingredients!);
        await recipes.ManageAsync(Guid.NewGuid(), original, revised);
        library = await reopened.LibraryAsync(null);
        var updated = library.Servings.Single();
        Assert.That(updated.Id, Is.EqualTo(portion.Id));
        Assert.That(updated.SourceName, Is.EqualTo("Cooked"));
        Assert.That(updated.Nutrition!.Kcal, Is.EqualTo(0.617).Within(1e-12));
        servings = new NutritionLibraryViewModel(null, NutritionLibraryKind.Servings, reopened, _provider);
        await servings.ManageAsync(Guid.NewGuid(), updated,
            NutritionLibraryViewModel.PrepareServing("Large", 100, library.Recipes.Single()));
        Assert.That((await reopened.LibraryAsync(null)).Servings.Single().Nutrition!.Kcal, Is.EqualTo(6.17).Within(1e-12));

        recipes.Reset("");
        await recipes.ManageAsync(Guid.NewGuid(), library.Recipes.Single(), null);
        library = await reopened.LibraryAsync(null);
        Assert.That(library.Recipes, Is.Empty);
        var orphan = library.Servings.Single();
        Assert.That(orphan.RecipeId, Is.Null);
        Assert.That(orphan.Nutrition, Is.Null);
        Assert.That(DiaryPortions.Number(snapshot["kcal"]), Is.EqualTo(1.234).Within(1e-12));
        servings.Reset("");
        await servings.ManageAsync(Guid.NewGuid(), orphan, null);
        Assert.That((await reopened.LibraryAsync(null)).Servings, Is.Empty);
        Assert.That(await reopened.GetFoodsAsync(), Is.Empty);
    }

    /// <summary>Checks that a stale acknowledgement cannot erase a newer pending serving.</summary>
    /// <returns>Completion of the conflict and retry checks.</returns>
    [Test]
    public async Task EditingPendingServingInvalidatesTheDispatchedBatch()
    {
        var milk = new FoodDto { Name = "Milk", Unit = "ml" };
        await _store.SaveAsync(milk);
        var serving = new ServingRequest(Guid.NewGuid(), "Cup", 125);
        await _store.SaveServingAsync(milk, serving);
        var sent = (await _store.GetFoodsAsync()).ToArray();
        var revised = serving with { Weight = 250 };
        await _store.ChangeServingAsync(milk, serving, milk, revised);
        Assert.ThrowsAsync<DataStoreException>(() => _store.AcknowledgeAsync(sent));
        var pending = (await _store.GetFoodsAsync()).Single();
        Assert.That(pending.Servings, Is.EqualTo(new[] { revised }));
        await _store.ChangeServingAsync(pending, revised, null, null);
        Assert.That((await _store.GetFoodsAsync()).Single().Servings, Is.Empty);
    }

    /// <summary>Checks that account changes invalidate open editors before any write.</summary>
    [Test]
    public void OldEditorCannotSaveIntoAnotherAccount()
    {
        var model = new NutritionLibraryViewModel(null, NutritionLibraryKind.Recipes, _store, _provider);
        _provider.AccountRevision++;
        Assert.ThrowsAsync<DataStoreException>(() => model.ManageAsync(Guid.NewGuid(), null, null));
    }

    /// <summary>Checks optional fields, duplicate links, invalid inputs and volume-only recipe restrictions.</summary>
    [Test]
    public void RecipeValidationRetainsUnitAndSourceBoundaries()
    {
        var ingredient = new RecipeIngredient(null, "Water", "ml", 250, null, null, null, null, null);
        var recipe = NutritionLibraryViewModel.PrepareRecipe("Water", null, [ingredient]);
        Assert.That(recipe.MealWeightInGrams, Is.Null);
        Assert.That(recipe.Kcal, Is.Zero);
        Assert.That(recipe.Fiber, Is.Zero);
        Assert.Throws<DataStoreException>(() => NutritionLibraryViewModel.PrepareServing("Glass", 50, recipe));
        Assert.Throws<DataStoreException>(() => NutritionLibraryViewModel.PrepareRecipe("Water", null,
            [ingredient with { Protein = -1 }]));
        Assert.Throws<DataStoreException>(() => NutritionLibraryViewModel.PrepareRecipe("Water", null,
            [ingredient with { Amount = double.NaN }]));
        var saved = ingredient with { LocalFoodId = Guid.NewGuid() };
        Assert.Throws<DataStoreException>(() => NutritionLibraryViewModel.PrepareRecipe("Water", null, [saved, saved]));
    }

    /// <summary>Checks full-library matching, equal names, stable page boundaries and search reset.</summary>
    /// <returns>Completion of the standalone browser checks.</returns>
    [Test]
    public async Task LibrarySearchResetsAfterTwoPagesAndFindsUnloadedEntries()
    {
        var foods = Enumerable.Range(1, 21).Select(index => new FoodDto { Name = index == 1 ? "Yam" : "Apple" }).ToList();
        foreach (var food in foods)
        {
            await _store.SaveAsync(food);
        }

        var browser = new NutritionLibraryViewModel(null, NutritionLibraryKind.Foods, _store, _provider);
        await browser.PrepareBrowserPageAsync(default);
        var first = browser.TakeBrowserPage();
        Assert.That(first, Has.Length.EqualTo(10));
        await browser.PrepareBrowserPageAsync(default);
        var second = browser.TakeBrowserPage();
        Assert.That(second, Has.Length.EqualTo(10));
        Assert.That(first.Concat(second).Select(row => ((FoodDto)row.Source).Id),
            Is.EqualTo(foods.AsEnumerable().Reverse().Take(20).Select(food => food.Id)));
        Assert.That(browser.HasMore, Is.True);
        browser.Reset(" yam ");
        await browser.PrepareBrowserPageAsync(default);
        Assert.That(((FoodDto)browser.TakeBrowserPage().Single().Source).Id, Is.EqualTo(foods.First().Id));
        Assert.That(browser.HasMore, Is.False);
    }

    /// <summary>Scanned products lead the reopened library even after an older match is edited.</summary>
    /// <param name="unit">The catalogue measurement basis for a food or drink.</param>
    /// <returns>Completion of the lookup, persistence and browser assertions.</returns>
    [TestCase("g")]
    [TestCase("ml")]
    public async Task BarcodeCreationLeadsFreshAndFilteredPagesAfterEdit(string unit)
    {
        var older = new FoodDto { Name = "Apple" };
        await _store.SaveAsync(older);
        var browser = new NutritionLibraryViewModel(null, NutritionLibraryKind.Foods, _store, _provider);
        await browser.PrepareBrowserPageAsync(default);
        var response = System.Text.Json.JsonSerializer.Serialize(new
        {
            status = 1,
            product = new
            {
                product_name = "Zest apple",
                nutriments = new Dictionary<string, int> { [$"energy-kcal_100{unit}"] = 42 }
            }
        });
        using var http = new HttpClient(new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(response)));
        var scan = await new OpenFoodFactsService(http).LookupAsync("12345678");
        Assert.That(scan, Is.Not.Null);
        var created = new FoodDto { Name = scan!.Name, Unit = scan.Unit, Kcal = scan.Kcal };
        await _store.SaveAsync(created);
        Assert.That(browser.LocalFoodsChanged, Is.True);
        browser.Reset("");
        await browser.PrepareBrowserPageAsync(default);
        var newest = (FoodDto)browser.TakeBrowserPage().First().Source;
        Assert.That(newest.Id, Is.EqualTo(created.Id));
        Assert.That(newest.Unit, Is.EqualTo(unit));
        Assert.That(newest.Kcal, Is.EqualTo(42));

        older.Name = "Apple edited";
        await _store.SaveAsync(older);
        var reopened = new LocalFoodStore(_directory.FullName);
        var filtered = new NutritionLibraryViewModel(null, NutritionLibraryKind.Foods, reopened, _provider);
        filtered.Reset("APPLE");
        await filtered.PrepareBrowserPageAsync(default);
        var matches = filtered.TakeBrowserPage().Select(row => (FoodDto)row.Source).ToArray();
        Assert.That(matches.Select(food => food.Id), Is.EqualTo(new[] { created.Id, older.Id }));
        Assert.That(matches.Select(food => food.Name), Is.EqualTo(new[] { "Zest apple", "Apple edited" }));
    }

    /// <summary>Checks manual recipe totals, empty fibre and precision retention when changing only a name.</summary>
    [Test]
    public void ManualIngredientUsesEnteredTotalsAndPreservesAnUneditedBasis()
    {
        var original = new RecipeIngredient(null, "Soup", "ml", 125, 1.23456789, 0, 0, 0, null);
        var entered = original with { Name = "Broth", Kcal = 1.23456789 * 125 / 100, Protein = 5 };
        var saved = NutritionLibraryViewModel.ManualIngredient(original, entered);
        Assert.That(saved.Name, Is.EqualTo("Broth"));
        Assert.That(saved.Kcal, Is.EqualTo(1.23456789));
        Assert.That(saved.Protein, Is.EqualTo(4));
        Assert.That(saved.Fiber, Is.Zero);
        Assert.That(NutritionLibraryViewModel.PrepareRecipe("Lunch", null, [saved]).Protein, Is.EqualTo(5));
        Assert.Throws<DataStoreException>(() =>
            NutritionLibraryViewModel.ManualIngredient(original, entered with { Amount = 0 }));
    }

    /// <summary>Checks identity, exact nutrient comparison, deletion and account invalidation in the local browser.</summary>
    /// <returns>The completed sequence of stale selection checks.</returns>
    [Test]
    public async Task FoodResolutionRejectsInvisiblePrecisionChangesAndDeletedRows()
    {
        var food = new FoodDto { Name = "Oats", Kcal = 1.234 };
        await _store.SaveAsync(food);
        var model = new NutritionLibraryViewModel(null, NutritionLibraryKind.Foods, _store, _provider);
        await model.PrepareBrowserPageAsync(default);
        var choice = model.TakeBrowserPage().Single();
        var selected = await model.ResolveFoodAsync(choice, default);
        Assert.That(selected.Id, Is.EqualTo(food.Id));
        Assert.That(selected.Kcal, Is.EqualTo(1.234));
        selected.Kcal = 1.233;
        await _store.SaveAsync(selected);
        Assert.That(model.LocalFoodsChanged, Is.True);
        var changed = Assert.ThrowsAsync<DataStoreException>(() => model.ResolveFoodAsync(choice, default));
        Assert.That(changed!.Message, Does.Contain("changed"));
        model.Reset("Oats");
        await model.PrepareBrowserPageAsync(default);
        var refreshed = model.TakeBrowserPage().Single();
        Assert.That(refreshed.Details, Is.EqualTo(choice.Details));
        await model.DeleteAsync(await model.ResolveFoodAsync(refreshed, default));
        var missing = Assert.ThrowsAsync<DataStoreException>(() => model.ResolveFoodAsync(refreshed, default));
        Assert.That(missing!.Message, Does.Contain("unavailable"));
        await _store.SaveAsync(food);
        _provider.AccountRevision++;
        Assert.ThrowsAsync<DataStoreException>(() => model.ResolveFoodAsync(choice, default));
        Assert.ThrowsAsync<DataStoreException>(() => model.DeleteAsync(food));
        Assert.That((await _store.GetFoodsAsync()).Single().Id, Is.EqualTo(food.Id));
    }

    /// <summary>Checks pending serving creation, stale destinations, atomic reassignment and removal.</summary>
    /// <returns>The persisted state after each confirmed operation.</returns>
    [Test]
    public async Task ReassignmentKeepsTheOriginalRequestUntilTheNewSourceIsConfirmed()
    {
        var milk = new FoodDto { Name = "Milk", Unit = "ml", Kcal = 42.123 };
        var juice = new FoodDto { Name = "Juice", Unit = "ml", Kcal = 60 };
        await _store.SaveAsync(milk);
        await _store.SaveAsync(juice);
        var servings = new NutritionLibraryViewModel(null, NutritionLibraryKind.Servings, _store, _provider);
        var source = servings.Sources(NutritionLibraryKind.Foods, "Milk");
        await source.PrepareBrowserPageAsync(default);
        var selected = (FoodDto)source.TakeBrowserPage().Single().Source;
        var draft = NutritionLibraryViewModel.PrepareServing("Glass", 200, selected);
        Assert.That(draft.Nutrition!.Kcal, Is.EqualTo(84.246).Within(1e-12));
        var requestId = Guid.NewGuid();
        await servings.ManageAsync(requestId, null, draft, selected);
        var request = new ServingRequest(requestId, "Glass", 200);
        var revision = _store.SyncRevision;
        await _store.SaveServingAsync(selected, request);
        Assert.That(_store.SyncRevision, Is.EqualTo(revision));
        Assert.ThrowsAsync<DataStoreException>(() => _store.DeleteBatchAsync([juice.Id, milk.Id]));
        Assert.ThrowsAsync<DataStoreException>(() => _store.SaveAsync(new FoodDto { Id = milk.Id, Name = "Milk", Unit = "g" }));
        Assert.ThrowsAsync<DataStoreException>(() => _store.ChangeServingAsync(selected, request, new FoodDto(), request));
        Assert.That(_store.SyncRevision, Is.EqualTo(revision));
        servings.Reset("Glass");
        await servings.PrepareBrowserPageAsync(default);
        var pending = servings.TakeBrowserPage().Single();
        Assert.That(pending.Details, Does.Contain("Milk"));
        var moved = NutritionLibraryViewModel.PrepareServing("Cup", 125, juice);
        await servings.ManageAsync(Guid.NewGuid(), pending.Source, moved, juice);
        var foods = await new LocalFoodStore(_directory.FullName).GetFoodsAsync();
        Assert.That(foods.Single(food => food.Id == milk.Id).Servings, Is.Empty);
        Assert.That(foods.Single(food => food.Id == juice.Id).Servings!.Single(), Is.EqualTo(new ServingRequest(requestId, "Cup", 125)));
        Assert.ThrowsAsync<DataStoreException>(() => _store.ChangeServingAsync(selected, request, null, null));
        servings.Reset("");
        await servings.PrepareBrowserPageAsync(default);
        await servings.ManageAsync(Guid.NewGuid(), servings.TakeBrowserPage().Single().Source, null);
        await _store.DeleteBatchAsync([juice.Id, milk.Id]);
        Assert.That(await _store.GetFoodsAsync(), Is.Empty);
        Assert.ThrowsAsync<DataStoreException>(() => _store.SaveServingAsync(selected, request));
    }

    /// <summary>Checks rejected nutrition before a file or revision can be committed.</summary>
    /// <param name="unit">Submitted measurement.</param>
    /// <param name="calories">Submitted calorie amount.</param>
    /// <returns>The completed read-back check.</returns>
    [TestCase("kg", 1)]
    [TestCase("g", -1)]
    [TestCase("ml", double.NaN)]
    [TestCase("g", double.PositiveInfinity)]
    public async Task InvalidPendingFoodCannotReplaceAnExistingRecord(string unit, double calories)
    {
        var original = new FoodDto { Name = "Oats", Kcal = 1.234 };
        await _store.SaveAsync(original);
        var revision = _store.SyncRevision;
        var edit = new FoodDto { Id = original.Id, Name = "Changed", Unit = unit, Kcal = calories };
        Assert.ThrowsAsync<DataStoreException>(() => _store.SaveAsync(edit));
        Assert.That(_store.SyncRevision, Is.EqualTo(revision));
        var stored = (await _store.GetFoodsAsync()).Single();
        Assert.That(stored.Name, Is.EqualTo("Oats"));
        Assert.That(stored.Kcal, Is.EqualTo(1.234));
        Assert.That(stored.Fiber, Is.Zero);
    }

    /// <summary>Checks that the unified form creates one pending serving in the reviewed food's unit.</summary>
    /// <returns>Completion of the local food and serving writes.</returns>
    [Test]
    public async Task ServingEditorKeepsVolumeAndPendingFoodIdentity()
    {
        var milk = new FoodDto { Name = "Milk", Unit = "ml", Kcal = 42.125 };
        await _store.SaveAsync(milk);
        var editor = new NutritionLibraryViewModel(null, NutritionLibraryKind.Servings, _store, _provider);
        var draft = NutritionLibraryViewModel.PrepareServing("Cup", 125, milk);
        await editor.SubmitDefinitionAsync(null, draft, milk);
        var food = (await _store.GetFoodsAsync()).Single();
        var pending = (food, food.Servings!.Single());
        var row = NutritionLibraryViewModel.DescribeSource(pending);
        Assert.That(row.Caption, Does.Contain("125 ml"));
        Assert.That(row.Values!.Kcal, Is.EqualTo(52.65625));
        Assert.That(editor.SourceKinds(pending), Is.EqualTo(new[] { NutritionLibraryKind.Foods }));
    }

    /// <summary>Checks recipe card precision and the allowed source libraries for retained servings.</summary>
    /// <returns>Completion of recipe and linked serving persistence.</returns>
    [Test]
    public async Task RecipeCardsAndServingEditorShareTheSavedBasis()
    {
        var ingredient = new RecipeIngredient(null, "Oats", "g", 50, 93.125, 5, 10, 2, 1);
        var recipe = NutritionLibraryViewModel.PrepareRecipe("Porridge", 200, [ingredient]);
        var editor = new NutritionLibraryViewModel(null, NutritionLibraryKind.Recipes, _store, _provider);
        Assert.That(NutritionLibraryViewModel.Contribution(ingredient).Kcal, Is.EqualTo(recipe.Kcal));
        await editor.SubmitDefinitionAsync(null, recipe, null);
        var saved = (await _store.LibraryAsync(null)).Recipes.Single();
        var servings = editor.Sources(NutritionLibraryKind.Servings, "");
        var portion = NutritionLibraryViewModel.PrepareServing("Bowl", 100, saved);
        await servings.SubmitDefinitionAsync(null, portion, saved);
        var row = (await _store.LibraryAsync(null)).Servings.Single();
        Assert.That(NutritionLibraryViewModel.DescribeSource(row).Values!.Kcal, Is.EqualTo(23.28125));
        Assert.That(servings.SourceKinds(row), Is.EqualTo(new[] { NutritionLibraryKind.Recipes }));
        Assert.That(servings.SourceKinds(null), Has.Length.EqualTo(2));
    }

    /// <summary>Guards the food-backed creation route when an editor outlives the signed-in account.</summary>
    [Test]
    public void ServingCreationRejectsAnAccountChange()
    {
        var editor = new NutritionLibraryViewModel(null, NutritionLibraryKind.Servings, _store, _provider);
        var food = new FoodDto { Name = "Bread" };
        var portion = NutritionLibraryViewModel.PrepareServing("Slice", 30, food);
        _provider.AccountRevision++;
        Assert.ThrowsAsync<DataStoreException>(() => editor.SubmitDefinitionAsync(null, portion, food));
    }
}
