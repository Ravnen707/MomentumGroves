using Microsoft.Playwright;
using MomentumGroves.PlaywrightTests.Helper;
using static MomentumGroves.PlaywrightTests.Helper.MutationChecks;

namespace MomentumGroves.PlaywrightTests;

[TestFixture]
public class FoodDiaryTests : NutritionPageTest
{
    private const string NutritionEndpoint = "**/api/momentum-data/nutrition";

    /// <summary>Exercises meal creation, editing, copy validation, duplication and removal with live totals.</summary>
    /// <returns>A task completed when the last meal has been removed.</returns>
    [Test]
    public async Task MealsRefreshEntriesAndNutritionAfterConfirmedWrites()
    {
        await OpenDiaryAsync();
        await Page.Locator("#open-food").ClickAsync();
        var dialog = Page.Locator("#food-dialog");
        var name = dialog.Locator("#food-meal-name");
        var save = dialog.Locator("#food-save-meal");
        var warning = dialog.Locator("#food-warning");
        await dialog.Locator("#food-manual").ClickAsync();
        await FillFoodAsync(dialog.Locator("#food-form"), "Grain");
        await dialog.Locator("#food-add-ingredient").ClickAsync();
        await Expect(dialog.Locator("#food-ingredient-count")).ToHaveTextAsync("1 added");
        var combined = dialog.Locator("#food-meal-totals");
        var quantity = dialog.Locator("#food-ingredient-list input");
        await quantity.FillAsync("200");
        await Expect(combined).ToContainTextAsync("200 kcal · P 10 g · C 40 g");
        await quantity.FillAsync("0");
        await Expect(combined).ToContainTextAsync("Check ingredient");
        await quantity.FillAsync("100");
        await Expect(combined).ToContainTextAsync("100 kcal");
        await name.FillAsync("   ");
        await save.ClickAsync();
        await Expect(warning).ToHaveTextAsync("Enter a meal name.");
        await Expect(dialog).ToBeVisibleAsync();
        await Expect(dialog.Locator("#food-ingredient-list")).ToContainTextAsync("100 kcal");
        await name.FillAsync("Lunch");
        await RejectAsync(dialog, save, NutritionEndpoint, warning, name, "Lunch");
        await Expect(dialog.Locator("#food-ingredient-list")).ToContainTextAsync("Grain");
        await ExpectTotalsAsync(0, 0);
        await SubmitAsync(dialog, save);
        await ExpectTotalsAsync(1, 100, protein: 5, carbs: 20, fiber: 2);
        var row = Page.Locator("#food-list .meal-row");
        await Expect(row.Locator("strong")).ToHaveTextAsync("Lunch");
        await row.Locator("[data-edit]").ClickAsync();
        await name.FillAsync("Dinner");
        await dialog.Locator("#food-manual").ClickAsync();
        await FillFoodAsync(dialog.Locator("#food-form"), "Bread");
        await dialog.Locator("#food-add-ingredient").ClickAsync();
        await Expect(dialog.Locator("#food-ingredient-count")).ToHaveTextAsync("2 added");
        await Expect(combined).ToContainTextAsync("200 kcal");
        var bread = dialog.Locator(".food-ingredient-row").Filter(new() { HasText = "Bread" });
        await bread.GetByText("Remove").ClickAsync();
        await Expect(bread).ToHaveCountAsync(0);
        await Expect(combined).ToContainTextAsync("100 kcal");
        await Expect(dialog.Locator("#food-ingredient-count")).ToHaveTextAsync("1 added");
        await dialog.Locator("#food-manual").ClickAsync();
        await FillFoodAsync(dialog.Locator("#food-form"), "Rice");
        await dialog.Locator("#food-add-ingredient").ClickAsync();
        await RejectAsync(dialog, save, NutritionEndpoint, warning, name, "Dinner");
        await ExpectTotalsAsync(1, 100, protein: 5, carbs: 20, fiber: 2);
        await Expect(dialog.Locator("#food-ingredient-list")).ToContainTextAsync("Rice");
        await SubmitAsync(dialog, save);
        await Expect(row.Locator("strong")).ToHaveTextAsync("Dinner");
        await ExpectTotalsAsync(1, 200, protein: 10, carbs: 40, fiber: 4);
        await Expect(row).ToContainTextAsync("200 kcal");
        await Expect(row).ToContainTextAsync("Fibre: 4 g");

        await Page.Locator("#open-copy-meal").ClickAsync();
        var copy = Page.Locator("#copy-meal-dialog");
        var next = copy.Locator("#copy-meal-button");
        var date = await Page.Locator("#selected-date").InputValueAsync();
        await copy.Locator("#copy-date").FillAsync(date);
        await next.ClickAsync();
        await Expect(copy.Locator("#copy-message")).ToHaveTextAsync("Choose a previous meal.");
        await Expect(copy).ToBeVisibleAsync();
        await Expect(copy.Locator("#copy-date")).ToHaveValueAsync(date);
        await copy.Locator("#copy-meal").SelectOptionAsync(new SelectOptionValue { Index = 1 });
        await SubmitAsync(copy, next);
        await Expect(name).ToHaveValueAsync("Dinner");
        await name.FillAsync("Second dinner");
        await SubmitAsync(dialog, save);
        await ExpectTotalsAsync(2, 400, protein: 20, carbs: 80, fiber: 8);
        await DeleteAsync(row.Filter(new() { HasText = "Second dinner" }).Locator("[data-remove]"));
        await ExpectTotalsAsync(1, 200, protein: 10, carbs: 40, fiber: 4);
        await Expect(row.Locator("strong")).ToHaveTextAsync("Dinner");
        await DeleteAsync(row.Locator("[data-remove]"));
        await ExpectTotalsAsync(0, 0);
        await Expect(Page.Locator("#food-list")).ToHaveTextAsync("No entries for this date.");
    }

    /// <summary>Verifies the drink picker and separate entry editor on failed and successful saves.</summary>
    /// <returns>A task completed after checking the restored totals and the recent drink in the picker.</returns>
    [Test]
    public async Task DrinkChangesPreserveRejectedDraftsAndRefreshCalories()
    {
        await OpenDiaryAsync();
        await Page.Locator("#open-drink").ClickAsync();
        var drink = Page.Locator("#drink-dialog");
        await drink.Locator("#drink-results button").Filter(new() { HasText = "Water" }).ClickAsync();
        await drink.Locator("#drink-name").FillAsync("Juice");
        await drink.Locator("#drink-ml").FillAsync("0");
        await drink.Locator("[type=submit]").ClickAsync();
        await Expect(drink.Locator("#drink-warning")).ToHaveTextAsync("Enter an amount greater than 0 ml.");
        await Expect(drink).ToBeVisibleAsync();
        await Expect(drink.Locator("#drink-name")).ToHaveValueAsync("Juice");
        await drink.Locator("#drink-ml").FillAsync("250");
        await drink.Locator("#drink-kcal").FillAsync("40");
        await Expect(drink.Locator("#drink-total-kcal")).ToHaveTextAsync("100 kcal");
        var save = drink.Locator("[type=submit]");
        await RejectAsync(drink, save, NutritionEndpoint, drink.Locator("#drink-warning"), drink.Locator("#drink-ml"),
            "250");
        await Expect(drink.Locator("#drink-name")).ToHaveValueAsync("Juice");
        await ExpectTotalsAsync(0, 0);
        await SubmitAsync(drink, save);
        await ExpectTotalsAsync(1, 100);
        var row = Page.Locator("#food-list .meal-row");
        await Expect(row.Locator("strong")).ToHaveTextAsync("Juice");
        await row.Locator("[data-edit]").ClickAsync();
        var editor = Page.Locator("#edit-meal-dialog");
        var update = editor.Locator("[type=submit]");
        var name = editor.Locator("[name=name]");
        await name.FillAsync("   ");
        await update.ClickAsync();
        await Expect(editor.Locator("#edit-meal-message")).ToHaveTextAsync("Enter a name.");
        await Expect(editor).ToBeVisibleAsync();
        await Expect(editor.Locator("[name=kcal]")).ToHaveValueAsync("100");
        await name.FillAsync("Revised juice");
        await editor.Locator("#edit-meal-details summary").ClickAsync();
        await editor.Locator("[name=kcal]").FillAsync("130");
        await RejectAsync(editor, update, NutritionEndpoint, editor.Locator("#edit-meal-message"), name,
            "Revised juice");
        await Expect(editor.Locator("[name=kcal]")).ToHaveValueAsync("130");
        await ExpectTotalsAsync(1, 100);
        await SubmitAsync(editor, update);
        await Expect(row.Locator("strong")).ToHaveTextAsync("Revised juice");
        await Expect(row).ToContainTextAsync("130 kcal");
        await ExpectTotalsAsync(1, 130);
        var snapshot = await ReadOnlyMealAsync();
        Assert.That(snapshot["type"]!.ToString(), Is.EqualTo("drink"));
        Assert.That(snapshot["unit"]!.ToString(), Is.EqualTo("ml"));
        Assert.That(snapshot["ml"]!.GetValue<double>(), Is.EqualTo(250));
        Assert.That(snapshot["per100ml"]!["kcal"]!.GetValue<double>(), Is.EqualTo(52));
        await DeleteAsync(row.Locator("[data-remove]"));
        await ExpectTotalsAsync(0, 0);
        await Page.Locator("#open-drink").ClickAsync();
        await Expect(drink.Locator("#drink-results button").Filter(new() { HasText = "Juice" })).ToBeVisibleAsync();
        await ExpectOriginalAsync(Page);
    }

    /// <summary>Checks the uncertain save path where a network timeout requires reconciliation before retry.</summary>
    /// <returns>A task completed after checking the draft, error and unchanged diary.</returns>
    [Test]
    public async Task TimedOutDrinkSaveKeepsDraftAndDoesNotClaimSuccess()
    {
        await OpenDiaryAsync();
        await Page.Locator("#open-drink").ClickAsync();
        var dialog = Page.Locator("#drink-dialog");
        await dialog.Locator("#drink-results button").Filter(new() { HasText = "Water" }).ClickAsync();
        await dialog.Locator("#drink-name").FillAsync("Sparkling water");
        await dialog.Locator("#drink-ml").FillAsync("350");
        await Page.RouteAsync(NutritionEndpoint, route => route.AbortAsync("timedout"), new() { Times = 1 });
        await dialog.Locator("[type=submit]").ClickAsync();
        await Expect(dialog.Locator("#drink-warning")).ToContainTextAsync("Save not confirmed");
        await Expect(Page.Locator("#momentum-data-error")).ToContainTextAsync("Reload to check the stored data");
        await Expect(dialog).ToBeVisibleAsync();
        await Expect(dialog.Locator("#drink-name")).ToHaveValueAsync("Sparkling water");
        await Expect(dialog.Locator("#drink-ml")).ToHaveValueAsync("350");
        await ExpectTotalsAsync(0, 0);
    }

    /// <summary>Checks that day flags immediately hide and restore nutrition targets.</summary>
    /// <param name="flag">The day flag being toggled.</param>
    /// <param name="status">The active status text.</param>
    /// <returns>A task completed when normal display resumes.</returns>
    [TestCase("sick-day", "Sick day:")]
    [TestCase("cheat-day", "Cheat day:")]
    public async Task DayFlagsRefreshTargetDisplay(string flag, string status)
    {
        await OpenDiaryAsync();
        var toggle = Page.Locator("#" + flag);
        var message = Page.Locator($"#{flag}-status");
        await toggle.CheckAsync();
        await Expect(message).ToContainTextAsync(status);
        await Expect(Page.Locator("#food-kcal")).ToHaveTextAsync("0 kcal");
        await Expect(Page.Locator("#food-protein, #food-carbs, #food-fat"))
            .ToHaveTextAsync(new[] { "0 g", "0 g", "0 g" });
        await Expect(Page.Locator("#food-list.cheat-day-entries")).ToHaveCountAsync(flag == "cheat-day" ? 1 : 0);
        await toggle.UncheckAsync();
        await Expect(message).Not.ToContainTextAsync(status);
        await Expect(Page.Locator(".cheat-day-active, .cheat-day-entries, .cheat-day-stats")).ToHaveCountAsync(0);
        await ExpectTotalsAsync(0, 0);
    }

    /// <summary>Waits for the initial diary render before marking the original document.</summary>
    /// <returns>A task completed when the empty diary is interactive.</returns>
    private async Task OpenDiaryAsync()
    {
        await Page.GotoAsync(BaseUrl + "/Food");
        await Expect(Page.Locator("#selected-date")).ToHaveValueAsync(OrdinaryDay);
        await Expect(Page.Locator("#meal-count")).ToHaveTextAsync("0 entries");
        await MarkDocumentAsync(Page);
    }

    /// <summary>Checks the list, count and intake together in the original document.</summary>
    /// <param name="count">Expected number of entries.</param>
    /// <param name="calories">Expected combined calorie intake.</param>
    /// <param name="protein">Expected protein in grams.</param>
    /// <param name="carbs">Expected carbohydrates in grams.</param>
    /// <param name="fiber">Expected fibre in grams when entries exist.</param>
    /// <returns>A task completed after all dependent displays match.</returns>
    private async Task ExpectTotalsAsync(int count, int calories, int protein = 0, int carbs = 0, int fiber = 0)
    {
        await Expect(Page.Locator("#food-list .meal-row")).ToHaveCountAsync(count);
        await Expect(Page.Locator("#meal-count")).ToHaveTextAsync($"{count} entries");
        await Expect(Page.Locator("#food-kcal")).ToHaveTextAsync($"{calories} / 0");
        await Expect(Page.Locator("#food-protein")).ToHaveTextAsync($"{protein} / 0 g");
        await Expect(Page.Locator("#food-carbs")).ToHaveTextAsync($"{carbs} / 0 g");
        await Expect(Page.Locator("#food-fat")).ToHaveTextAsync("0 / 0 g");
        await Expect(Page.Locator("#food-fiber")).ToHaveTextAsync(count == 0 ? "Not specified" : $"{fiber} / 0 g");
        await ExpectOriginalAsync(Page);
    }

    /// <summary>Checks same-day and rejected moves before verifying the complete transferred snapshot.</summary>
    /// <returns>Completion of the destination and source checks.</returns>
    [Test]
    public async Task MoveTransfersOneMealAfterConfirmation()
    {
        const string destinationDate = "2026-06-16";
        await OpenDiaryAsync();
        await Page.Locator("#open-food").ClickAsync();
        var meal = Page.Locator("#food-dialog");
        await meal.Locator("#food-manual").ClickAsync();
        await FillFoodAsync(meal.Locator("#food-form"), "Grain");
        await meal.Locator("#food-add-ingredient").ClickAsync();
        await meal.Locator("#food-meal-name").FillAsync("Lunch");
        await SubmitAsync(meal, meal.Locator("#food-save-meal"));
        var original = await ReadOnlyMealAsync();
        await Page.Locator("#food-list [data-move]").ClickAsync();
        var move = Page.Locator("#move-entry-dialog");
        var destination = move.Locator("[name=destination]");
        var submit = move.Locator("[type=submit]");
        await Expect(destination).ToHaveValueAsync(OrdinaryDay);
        await submit.ClickAsync();
        await Expect(move.Locator("output")).ToHaveTextAsync("Choose a different destination date.");
        Assert.That(System.Text.Json.Nodes.JsonNode.DeepEquals(original, await ReadOnlyMealAsync()), Is.True);
        await destination.FillAsync(destinationDate);
        await RejectAsync(move, submit, NutritionEndpoint, move.Locator("output"), destination, destinationDate);
        await ExpectTotalsAsync(1, 100, 5, 20, 2);
        await SubmitAsync(move, submit);
        await ExpectTotalsAsync(0, 0);
        await Page.Locator("#selected-date").FillAsync(destinationDate);
        await ExpectTotalsAsync(1, 100, 5, 20, 2);
        await Expect(Page.Locator("#food-list .meal-row strong")).ToHaveTextAsync("Lunch");
        original["date"] = destinationDate;
        Assert.That(System.Text.Json.Nodes.JsonNode.DeepEquals(original, await ReadOnlyMealAsync()), Is.True);
        await Page.Locator("#selected-date").FillAsync(OrdinaryDay);
        await ExpectTotalsAsync(0, 0);
    }

    /// <summary>Reads the sole persisted diary entry from the isolated server.</summary>
    /// <returns>The complete snapshot, including the original ingredient measurements.</returns>
    private async Task<System.Text.Json.Nodes.JsonObject> ReadOnlyMealAsync()
    {
        var response = await Context.APIRequest.GetAsync(BaseUrl + "/api/momentum-data");
        await Expect(response).ToBeOKAsync();
        var state = System.Text.Json.Nodes.JsonNode.Parse(await response.TextAsync())!;
        return state["sunhed.food.v1"]!.AsArray().Single()!.AsObject();
    }

    /// <summary>Checks whole serving validation, display precision and the actual stored meal and basis.</summary>
    /// <returns>Completion of the isolated SQLite diary read after registration.</returns>
    [Test]
    public async Task ThreeServingsStoreThreePointSevenZeroTwoCalories()
    {
        var food = await Context.APIRequest.PostAsync(BaseUrl + "/api/library/foods", new()
        {
            DataObject = new { name = "Oats", unit = "g", kcal = 12.34, protein = 0, carbs = 0, fat = 0 }
        });
        await Expect(food).ToBeOKAsync();
        using var created = System.Text.Json.JsonDocument.Parse(await food.TextAsync());
        var serving = await Context.APIRequest.PostAsync(BaseUrl + "/api/library/servings", new()
        {
            DataObject = new { name = "Scoop", weight = 10, foodId = created.RootElement.GetProperty("id").GetInt64() }
        });
        await Expect(serving).ToBeOKAsync();
        await OpenDiaryAsync();
        await Page.Locator("#open-food").ClickAsync();
        var dialog = Page.Locator("#food-dialog");
        await dialog.Locator("[data-food-source=servings]").ClickAsync();
        await dialog.Locator("#serving-meal-search").FillAsync("Scoop");
        await dialog.Locator("#serving-meal-results button").ClickAsync();
        var form = dialog.Locator("#serving-meal-form");
        var amount = form.Locator("[name=quantity]");
        var add = form.Locator("[type=submit]");
        await amount.FillAsync("1.5");
        await Expect(add).ToBeDisabledAsync();
        await amount.FillAsync("3");
        await Expect(form.Locator("#serving-meal-preview")).ToContainTextAsync("3.7 kcal");
        await form.Locator("summary").ClickAsync();
        var calories = form.Locator("[name=serving-kcal]");
        await calories.FillAsync("-1");
        await Expect(add).ToBeDisabledAsync();
        await calories.FillAsync("2.5");
        await Expect(form.Locator("#serving-meal-preview")).ToContainTextAsync("7.5 kcal");
        await add.ClickAsync();
        await Expect(dialog.Locator("#food-meal-totals")).ToContainTextAsync("7.5 kcal");
        await dialog.Locator("#food-meal-name").FillAsync("Override");
        await SubmitAsync(dialog, dialog.Locator("#food-save-meal"));
        await Page.ReloadAsync();
        await MarkDocumentAsync(Page);
        var overrideRow = Page.Locator("#food-list .meal-row");
        await Expect(overrideRow).ToContainTextAsync("7.5 kcal");
        await overrideRow.Locator("[data-edit]").ClickAsync();
        await dialog.Locator("[aria-label='Edit nutrition for Scoop']").ClickAsync();
        await Expect(calories).ToHaveValueAsync("2.5");
        await calories.FillAsync("4");
        await add.ClickAsync();
        await Expect(dialog.Locator("#food-meal-totals")).ToContainTextAsync("12 kcal");
        await SubmitAsync(dialog, dialog.Locator("#food-save-meal"));
        await Expect(overrideRow).ToContainTextAsync("12 kcal");
        await DeleteAsync(overrideRow.Locator("[data-remove]"));
        await Expect(overrideRow).ToHaveCountAsync(0);
        await Page.Locator("#open-food").ClickAsync();
        await dialog.Locator("[data-food-source=servings]").ClickAsync();
        await dialog.Locator("#serving-meal-search").FillAsync("Scoop");
        await dialog.Locator("#serving-meal-results button").ClickAsync();
        await amount.FillAsync("3");
        await Expect(form.Locator("#serving-meal-preview")).ToContainTextAsync("3.7 kcal");
        await add.ClickAsync();
        await dialog.Locator("#food-meal-name").FillAsync("Breakfast");
        await SubmitAsync(dialog, dialog.Locator("#food-save-meal"));
        await Expect(Page.Locator("#food-list .meal-row")).ToContainTextAsync("3.7 kcal");
        var response = await Context.APIRequest.GetAsync(BaseUrl + "/api/momentum-data");
        await Expect(response).ToBeOKAsync();
        using var saved = System.Text.Json.JsonDocument.Parse(await response.TextAsync());
        var entry = saved.RootElement.GetProperty("sunhed.food.v1").EnumerateArray().Single();
        Assert.That(entry.GetProperty("kcal").GetDouble(), Is.EqualTo(3.702).Within(1e-12));
        var item = entry.GetProperty("ingredientItems").EnumerateArray().Single();
        Assert.That(item.GetProperty("servingQuantity").GetInt32(), Is.EqualTo(3));
        Assert.That(item.GetProperty("servingBasis").GetProperty("kcal").GetDouble(), Is.EqualTo(1.234).Within(1e-12));
    }

    /// <summary>Checks recipe selection and customization without replacing entered meal details.</summary>
    /// <returns>Completion of the isolated diary workflow.</returns>
    [Test]
    public async Task RecipeSelectionPreservesMealDetails()
    {
        await OpenDiaryAsync();
        await Page.RouteAsync("**/api/library/recipes", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = """
                   [{"name":"Porridge","measurementSize":100,"measurementUnit":"g","kcal":80,"protein":4,
                     "carbs":8,"fat":2,"fiber":1,"ingredients":[{"name":"Oats","unit":"g","amount":100,
                     "kcal":80,"protein":4,"carbs":8,"fat":2,"fiber":1}]}]
                   """
        }));
        await Page.Locator("#open-food").ClickAsync();
        var dialog = Page.Locator("#food-dialog");
        await dialog.Locator("#food-meal-name").FillAsync("Breakfast");
        await dialog.Locator("#food-meal-notes").FillAsync("Keep this");
        await dialog.Locator("[data-food-source=recipes]").ClickAsync();
        await dialog.Locator("#food-search").FillAsync("Porridge");
        await dialog.Locator("#food-search-results button").ClickAsync();
        await dialog.Locator("#food-customize-recipe").ClickAsync();
        await dialog.Locator("#food-recipe-ingredient-list input").FillAsync("50");
        await dialog.Locator("#food-add-ingredient").ClickAsync();
        await Expect(dialog.Locator("#food-meal-name")).ToHaveValueAsync("Breakfast");
        await Expect(dialog.Locator("#food-meal-notes")).ToHaveValueAsync("Keep this");
        await Expect(dialog.Locator("#food-meal-totals")).ToContainTextAsync("40 kcal");
        await SubmitAsync(dialog, dialog.Locator("#food-save-meal"));
        await Page.ReloadAsync();
        var meal = Page.Locator("#food-list .meal-row");
        await Expect(meal).ToContainTextAsync("Breakfast");
        await meal.Locator("[data-edit]").ClickAsync();
        await Expect(dialog.Locator("#food-meal-notes")).ToHaveValueAsync("Keep this");
    }
}
