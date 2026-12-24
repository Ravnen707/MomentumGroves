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

    /// <summary>Checks serving previews, rejected saves, successful retries and the final empty state.</summary>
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
        await Expect(dialog.Locator("#serving-editor-preview")).ToHaveTextAsync("442 kcal · P 0 g · C 0 g · F 50 g");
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
}
