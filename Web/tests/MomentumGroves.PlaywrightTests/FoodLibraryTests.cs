using Microsoft.Playwright;
using MomentumGroves.PlaywrightTests.Helper;
using static MomentumGroves.PlaywrightTests.Helper.MutationChecks;

namespace MomentumGroves.PlaywrightTests;

[TestFixture]
public class FoodLibraryTests : NutritionPageTest
{
    /// <summary>Verifies that food mutations update the list, nutrition and count while preserving the seeded food.</summary>
    /// <returns>A task completed after restoring the original list.</returns>
    [Test]
    public async Task FoodListAndCounterFollowChanges()
    {
        await Page.GotoAsync(BaseUrl + "/FoodLibrary/Foods");
        var count = Page.Locator("#library-food-count");
        var form = Page.Locator("#library-food-form");
        var save = form.Locator("[type=submit]");
        var row = Page.Locator("#library-food-list .library-item").Filter(new() { HasText = "Sample" });
        await Expect(count).ToHaveTextAsync("Showing 1 of 1 saved foods");
        await MarkDocumentAsync(Page);
        await FillFoodAsync(form, "Sample");
        await save.ClickAsync();
        await Expect(row.Locator("strong")).ToHaveTextAsync("Sample");
        await Expect(row.Locator("small")).ToHaveTextAsync("100 kcal · P 5 · C 20 · F 0 · Fibre 2 / 100 g");
        await Expect(form.Locator("[name=name]")).ToHaveValueAsync("");
        await Expect(count).ToHaveTextAsync("Showing 2 of 2 saved foods");
        await row.GetByText("Edit").ClickAsync();
        await Expect(Page.Locator("#library-food-heading")).ToHaveTextAsync("Edit food");
        await Expect(form.Locator("[name=kcal]")).ToHaveValueAsync("100");
        await form.Locator("[name=name]").FillAsync("Sample revised");
        await form.Locator("[name=kcal]").FillAsync("120");
        await form.Locator("[name=protein]").FillAsync("10");
        await form.Locator("[name=unit]").SelectOptionAsync("ml");
        await save.ClickAsync();
        await Expect(row.Locator("strong")).ToHaveTextAsync("Sample revised");
        await Expect(row.Locator("small")).ToHaveTextAsync("120 kcal · P 10 · C 20 · F 0 · Fibre 2 / 100 ml");
        await Expect(Page.Locator("#library-food-heading")).ToHaveTextAsync("Create food manually");
        await Expect(form.Locator("[name=kcal]")).ToHaveValueAsync("");
        await Expect(form.Locator("[name=unit]")).ToHaveValueAsync("g");
        await Expect(count).ToHaveTextAsync("Showing 2 of 2 saved foods");
        await DeleteAsync(row.GetByText("Delete"));
        await Expect(count).ToHaveTextAsync("Showing 1 of 1 saved foods");
        await Expect(row).ToHaveCountAsync(0);
        await Expect(Page.Locator("#library-food-list strong")).ToHaveTextAsync("Ekstra Jomfru Olivenolie");
        await ExpectOriginalAsync(Page);
    }

    /// <summary>Checks serving previews with known zero fibre, rejected saves, successful retries and the final empty state.</summary>
    /// <returns>A task completed when the serving has disappeared.</returns>
    [Test]
    public async Task ServingEditorPreservesFailedDraftsAndRefreshesList()
    {
        await Page.GotoAsync(BaseUrl + "/FoodLibrary/Servings");
        var status = Page.Locator("#library-serving-status");
        await Expect(status).ToHaveTextAsync("No saved servings found.");
        await MarkDocumentAsync(Page);
        await Page.Locator("#create-serving").ClickAsync();
        var dialog = Page.Locator("#serving-editor-dialog");
        var name = dialog.Locator("[name=name]");
        var weight = dialog.Locator("[name=weight]");
        var save = dialog.Locator("[type=submit]");
        var error = dialog.Locator("#serving-editor-message");
        var row = Page.Locator("#library-serving-list .library-item");
        await dialog.Locator("#serving-source-results button").ClickAsync();
        await name.FillAsync("Oil serving");
        await weight.FillAsync("0");
        await Expect(dialog.Locator("#serving-editor-preview")).ToContainTextAsync("greater than zero");
        await Expect(save).ToBeDisabledAsync();
        await Expect(dialog).ToBeVisibleAsync();
        await Expect(name).ToHaveValueAsync("Oil serving");
        await weight.FillAsync("50");
        await Expect(dialog.Locator("#serving-editor-preview")).ToHaveTextAsync("442 kcal · P 0 g · C 0 g · F 50 g · Fibre 0 g");
        await RejectAsync(dialog, save, "**/api/library/servings", error, name, "Oil serving");
        await Expect(weight).ToHaveValueAsync("50");
        await Expect(dialog.Locator("#serving-source-selection")).ToContainTextAsync("Ekstra Jomfru Olivenolie");
        await Expect(row).ToHaveCountAsync(0);
        await SubmitAsync(dialog, save);
        await Expect(row).ToContainTextAsync("Oil serving");
        await Expect(row.Locator("small")).ToHaveTextAsync("50 g · Ekstra Jomfru Olivenolie");
        await Expect(status).ToBeEmptyAsync();
        await row.GetByText("Edit").ClickAsync();
        await Expect(save).ToBeEnabledAsync();
        await name.FillAsync("   ");
        await save.ClickAsync();
        await Expect(error).ToHaveTextAsync("Enter a serving name.");
        await Expect(dialog).ToBeVisibleAsync();
        await Expect(weight).ToHaveValueAsync("50");
        await name.FillAsync("Small serving");
        await weight.FillAsync("25");
        await Expect(dialog.Locator("#serving-editor-preview")).ToContainTextAsync("221 kcal");
        await RejectAsync(dialog, save, "**/api/library/servings/*", error, weight, "25");
        await Expect(row).ToContainTextAsync("50 g");
        await SubmitAsync(dialog, save);
        await Expect(row.Locator("strong")).ToHaveTextAsync("Small serving");
        await Expect(row.Locator("small")).ToHaveTextAsync("25 g · Ekstra Jomfru Olivenolie");
        await ExpectOriginalAsync(Page);
        await CheckServingInDiaryAsync();
        await DeleteAsync(row.GetByText("Delete"));
        await Expect(status).ToHaveTextAsync("No saved servings found.");
        await Expect(row).ToHaveCountAsync(0);
        await ExpectOriginalAsync(Page);
    }

    /// <summary>Checks quantity scaling and uses the edited serving in a second tab while keeping the library open.</summary>
    /// <returns>A task completed after removing the resulting diary entry.</returns>
    private async Task CheckServingInDiaryAsync()
    {
        var diary = await Page.Context.NewPageAsync();
        try
        {
            await diary.GotoAsync(BaseUrl + "/Food");
            await Expect(diary.Locator("#selected-date")).ToHaveValueAsync(OrdinaryDay);
            await Expect(diary.Locator("#meal-count")).ToHaveTextAsync("0 entries");
            await MarkDocumentAsync(diary);
            await diary.Locator("#open-food").ClickAsync();
            var dialog = diary.Locator("#food-dialog");
            await dialog.Locator("[data-food-source=servings]").ClickAsync();
            await dialog.Locator("#serving-meal-search").FillAsync("Small serving");
            await dialog.Locator("#serving-meal-results button").ClickAsync();
            await dialog.Locator("[name=quantity]").FillAsync("2");
            await Expect(dialog.Locator("#serving-meal-preview")).ToContainTextAsync("50 g · 442 kcal");
            await dialog.Locator("#serving-meal-form [type=submit]").ClickAsync();
            await Expect(dialog.Locator("#serving-meal-panel")).ToBeHiddenAsync();
            await Expect(dialog.Locator("#food-meal-name")).ToHaveValueAsync("Small serving");
            await dialog.Locator("#food-ingredient-list input").FillAsync("3");
            await Expect(dialog.Locator("#food-ingredient-list")).ToContainTextAsync("75 g · 663 kcal");
            await SubmitAsync(dialog, dialog.Locator("#food-save-meal"));
            await Expect(diary.Locator("#food-kcal")).ToHaveTextAsync("663 / 0");
            await Expect(diary.Locator("#food-fat")).ToHaveTextAsync("75 / 0 g");
            var row = diary.Locator("#food-list .meal-row").Filter(new() { HasText = "Small serving" });
            await Expect(row).ToContainTextAsync("3 servings · 75 g · 663 kcal");
            await DeleteAsync(row.Locator("[data-remove]"));
            await Expect(diary.Locator("#meal-count")).ToHaveTextAsync("0 entries");
            await Expect(diary.Locator("#food-fat")).ToHaveTextAsync("0 / 0 g");
            await ExpectOriginalAsync(diary);
        }
        finally
        {
            await diary.CloseAsync();
        }
    }

    /// <summary>Finds older rows beyond the visible page and checks each newly appended identity exactly once.</summary>
    /// <returns>Completion of paging and query reset checks on the isolated library.</returns>
    [Test]
    public async Task SearchIncludesUnloadedFoodsAndRestartsAtTen()
    {
        await SaveBatchAsync(1, 20);
        await Page.GotoAsync(BaseUrl + "/FoodLibrary/Foods");
        var rows = Page.Locator("#library-food-list .library-item strong");
        var more = Page.Locator("#library-food-more");
        var search = Page.Locator("#library-saved-search");
        var ordered = Enumerable.Range(1, 20).Reverse().Select(index => $"Batch {index:00}").ToArray();
        await Expect(rows).ToHaveTextAsync(ordered.Take(10).ToArray());
        await search.FillAsync("Batch 01");
        await Expect(rows).ToHaveTextAsync("Batch 01");
        await Expect(more).ToBeHiddenAsync();
        await search.FillAsync("Batch");
        await Expect(rows).ToHaveTextAsync(ordered.Take(10).ToArray());
        await more.ClickAsync();
        await Expect(rows).ToHaveTextAsync(ordered);
        await Expect(more).ToBeHiddenAsync();
        await search.FillAsync("");
        await Expect(rows).ToHaveTextAsync(ordered.Take(10).ToArray());
        await more.ClickAsync();
        await Expect(rows).ToHaveTextAsync(ordered);
        await more.ClickAsync();
        await Expect(rows).ToHaveTextAsync(ordered.Append("Ekstra Jomfru Olivenolie").ToArray());
        await Expect(more).ToBeHiddenAsync();
    }

    /// <summary>Checks optional inputs and the unrounded persisted value after a name-only edit.</summary>
    /// <returns>Completion of the API read after both editor saves.</returns>
    [Test]
    public async Task FoodRenameRetainsUnroundedCaloriesAndResolvesBlankNutrients()
    {
        await Page.GotoAsync(BaseUrl + "/FoodLibrary/Foods");
        await Expect(Page.Locator("#library-food-count")).ToHaveTextAsync("Showing 1 of 1 saved foods");
        var form = Page.Locator("#library-food-form");
        var save = form.Locator("[type=submit]");
        await form.Locator("[name=name]").FillAsync("Precision");
        await form.Locator("[name=kcal]").FillAsync("1.234");
        await save.ClickAsync();
        var row = Page.Locator("#library-food-list .library-item").Filter(new() { HasText = "Precision" });
        await Expect(row.Locator("small")).ToContainTextAsync("1.23 kcal");
        await row.GetByText("Edit").ClickAsync();
        await Expect(form.Locator("[name=kcal]")).ToHaveValueAsync("1.23");
        await form.Locator("[name=name]").FillAsync("Precision renamed");
        await save.ClickAsync();
        await Expect(row.Locator("strong")).ToHaveTextAsync("Precision renamed");
        var response = await Context.APIRequest.GetAsync(BaseUrl + "/api/library/foods?q=Precision");
        await Expect(response).ToBeOKAsync();
        using var document = System.Text.Json.JsonDocument.Parse(await response.TextAsync());
        var food = document.RootElement.EnumerateArray().Single();
        Assert.That(food.GetProperty("kcal").GetDouble(), Is.EqualTo(1.234));
        foreach (var nutrient in new[] { "protein", "carbs", "fat", "fiber" })
        {
            Assert.That(food.GetProperty(nutrient).GetDouble(), Is.Zero, nutrient);
        }
    }

    /// <summary>Requires a name while accepting whitespace or empty input for all five nutrition fields.</summary>
    /// <returns>Completion of the persisted zero nutrition checks.</returns>
    [Test]
    public async Task BlankNutritionSavesAsZeroAfterCorrectingInvalidInput()
    {
        await Page.GotoAsync(BaseUrl + "/FoodLibrary/Foods");
        await Expect(Page.Locator("#library-food-count")).ToHaveTextAsync("Showing 1 of 1 saved foods");
        var form = Page.Locator("#library-food-form");
        await form.Locator("[name=name]").FillAsync("Water");
        await form.Locator("[name=unit]").SelectOptionAsync("ml");
        var fiber = form.Locator("[name=fiber]");
        await fiber.FillAsync("-0.01");
        await form.Locator("[type=submit]").ClickAsync();
        await Expect(Page.Locator("#library-food-message")).ToContainTextAsync("nonnegative");
        await fiber.FillAsync("   ");
        await form.Locator("[type=submit]").ClickAsync();
        var row = Page.Locator("#library-food-list .library-item").Filter(new() { HasText = "Water" });
        await Expect(row.Locator("small")).ToHaveTextAsync("0 kcal · P 0 · C 0 · F 0 · Fibre 0 / 100 ml");
        await Page.ReloadAsync();
        await Expect(row.Locator("small")).ToHaveTextAsync("0 kcal · P 0 · C 0 · F 0 · Fibre 0 / 100 ml");
    }

    /// <summary>Creates independently numbered foods in insertion order through the authenticated library.</summary>
    /// <param name="first">First batch number.</param>
    /// <param name="last">Inclusive final batch number.</param>
    /// <returns>The completed sequence of successful writes.</returns>
    private async Task SaveBatchAsync(int first, int last)
    {
        for (var index = first; index <= last; index++)
        {
            var response = await Context.APIRequest.PostAsync(BaseUrl + "/api/library/foods", new()
            {
                DataObject = new { name = $"Batch {index:00}", unit = "g", kcal = 1, carbs = 0, protein = 0, fat = 0 }
            });
            await Expect(response).ToBeOKAsync();
        }
    }

    /// <summary>Verifies recovery after a failed page and a concurrent insertion without gaps or duplicates.</summary>
    /// <returns>The completed browser workflow.</returns>
    [Test]
    public async Task RetryAfterConcurrentInsertionRestartsAtTheNewBoundary()
    {
        await SaveBatchAsync(1, 10);
        await Page.GotoAsync(BaseUrl + "/FoodLibrary/Foods");
        var rows = Page.Locator("#library-food-list .library-item strong");
        var more = Page.Locator("#library-food-more");
        var message = Page.Locator("#library-food-message");
        var ordered = Enumerable.Range(1, 11).Reverse().Select(index => $"Batch {index:00}").ToArray();
        await Expect(rows).ToHaveTextAsync(ordered.Skip(1).ToArray());
        await Page.RouteAsync("**/api/library/foods/paged*", route => route.FulfillAsync(new()
        {
            Status = 503,
            ContentType = "application/json",
            Body = """{"message":"Library unavailable"}"""
        }), new() { Times = 1 });
        await more.ClickAsync();
        await Expect(message).ToHaveTextAsync("Library unavailable");
        await Expect(more).ToHaveTextAsync("Retry");
        await Expect(rows).ToHaveTextAsync(ordered.Skip(1).ToArray());

        await SaveBatchAsync(11, 11);
        await more.ClickAsync();
        await Expect(rows).ToHaveTextAsync(ordered.Take(10).ToArray());
        await Expect(message).ToBeEmptyAsync();
        await more.ClickAsync();
        await Expect(rows).ToHaveTextAsync(ordered.Append("Ekstra Jomfru Olivenolie").ToArray());
        await Expect(more).ToBeHiddenAsync();
    }

    /// <summary>Checks full-library lookup, query reset and the distinct ordering of saved recipes and servings.</summary>
    /// <param name="recipes">Whether to browse newest recipes or alphabetically ordered servings.</param>
    /// <returns>The completed search and pagination workflow.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task SearchFindsHiddenDefinitionsAndRestoresTheFirstPage(bool recipes)
    {
        var food = await Context.APIRequest.PostAsync(BaseUrl + "/api/library/foods", new()
        {
            DataObject = new { name = "Oats", unit = "g", kcal = 120, protein = 4, carbs = 20, fat = 2, fiber = 3 }
        });
        await Expect(food).ToBeOKAsync();
        using var created = System.Text.Json.JsonDocument.Parse(await food.TextAsync());
        var foodId = created.RootElement.GetProperty("id").GetInt64();
        var library = recipes ? "recipes" : "servings";
        var names = Enumerable.Range(1, 11).Select(index => $"Breakfast {index:00}").ToArray();
        foreach (var name in names)
        {
            object definition = recipes
                ? new { name, finishedWeight = 100, ingredients = new[] { new { foodId, amount = 100 } } }
                : new { name, weight = 25, foodId, unit = "g" };
            var saved = await Context.APIRequest.PostAsync(BaseUrl + "/api/library/" + library, new() { DataObject = definition });
            await Expect(saved).ToBeOKAsync();
        }

        await Page.GotoAsync(BaseUrl + (recipes ? "/FoodLibrary/Recipes" : "/FoodLibrary/Servings"));
        var rows = Page.Locator(recipes ? "#library-recipe-list .library-item strong" : "#library-serving-list .library-item strong");
        var search = Page.Locator(recipes ? "#library-saved-recipe-search" : "#library-serving-search");
        var more = Page.Locator(recipes ? "#library-recipe-more" : "#library-serving-more");
        var ordered = recipes ? names.Reverse().ToArray() : names;
        await Expect(rows).ToHaveTextAsync(ordered.Take(10).ToArray());
        await search.FillAsync(ordered.Last().ToLowerInvariant());
        await Expect(rows).ToHaveTextAsync(ordered.Last());
        await Expect(more).ToBeHiddenAsync();
        await search.FillAsync("Breakfast");
        await Expect(rows).ToHaveTextAsync(ordered.Take(10).ToArray());
        await more.ClickAsync();
        await Expect(rows).ToHaveTextAsync(ordered);
        await Expect(more).ToBeHiddenAsync();
        await search.FillAsync("Breakfast 0");
        await Expect(rows).ToHaveTextAsync(ordered.Where(name => name.StartsWith("Breakfast 0", StringComparison.Ordinal)).ToArray());
        await Expect(more).ToBeHiddenAsync();
        await search.FillAsync("");
        await Expect(rows).ToHaveTextAsync(ordered.Take(10).ToArray());
        await Expect(more).ToBeVisibleAsync();
    }

    /// <summary>
    /// Preserves a failed edit and commits only corrected fields without rounding untouched measurements.
    /// </summary>
    /// <returns>The validation and persistence checks.</returns>
    [Test]
    public async Task RejectedMeasurementEditCanBeCorrectedWithoutPrecisionLoss()
    {
        await Page.GotoAsync(BaseUrl + "/FoodLibrary/Foods");
        var form = Page.Locator("#library-food-form");
        var save = form.Locator("[type=submit]");
        await Expect(Page.Locator("#library-food-count")).ToHaveTextAsync("Showing 1 of 1 saved foods");
        await form.Locator("[name=name]").FillAsync("Measured");
        await form.Locator("[name=kcal]").FillAsync("12.3456");
        await form.Locator("[name=fiber]").FillAsync("1.234");
        await save.ClickAsync();
        var row = Page.Locator("#library-food-list .library-item").Filter(new() { HasText = "Measured" });
        await Expect(row.Locator("small")).ToContainTextAsync("12.35 kcal");
        await row.GetByText("Edit").ClickAsync();
        var fiber = form.Locator("[name=fiber]");
        await fiber.FillAsync("-1");
        await save.ClickAsync();
        await Expect(Page.Locator("#library-food-message")).ToContainTextAsync("nonnegative");
        await Expect(fiber).ToHaveValueAsync("-1");
        await Expect(row.Locator("small")).ToContainTextAsync("Fibre 1.23");
        await fiber.FillAsync("2.567");
        await save.ClickAsync();
        await Expect(row.Locator("small")).ToContainTextAsync("Fibre 2.57");
        await Page.ReloadAsync();
        await Expect(row.Locator("small")).ToContainTextAsync("Fibre 2.57");
        var response = await Context.APIRequest.GetAsync(BaseUrl + "/api/library/foods?q=Measured");
        await Expect(response).ToBeOKAsync();
        using var document = System.Text.Json.JsonDocument.Parse(await response.TextAsync());
        var saved = document.RootElement.EnumerateArray().Single();
        Assert.That(saved.GetProperty("kcal").GetDouble(), Is.EqualTo(12.3456));
        Assert.That(saved.GetProperty("fiber").GetDouble(), Is.EqualTo(2.567));
    }
}
