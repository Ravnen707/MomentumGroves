using Microsoft.Playwright;
using MomentumGroves.PlaywrightTests.Helper;
using static MomentumGroves.PlaywrightTests.Helper.MutationChecks;

namespace MomentumGroves.PlaywrightTests;

[TestFixture]
public class RecipeTests : IsolatedPageTest
{
    /// <summary>Checks live recipe totals, creation time and persisted changes across the complete lifecycle.</summary>
    /// <returns>A task completed after verifying durable deletion.</returns>
    [Test]
    public async Task RecipeChangesRefreshImmediatelyAndPersist()
    {
        var name = $"Oil {Guid.NewGuid():N}";
        var edited = $"Edited {name}";
        await Page.GotoAsync(BaseUrl);
        await PlaywrightMethodsHelper.ClickMenuAsync(Page, "Food Library");
        await PlaywrightMethodsHelper.ClickLinkAsync(Page, "My Recipes");
        var list = Page.Locator("#library-recipe-list");
        var rows = list.Locator(".library-item");
        var row = rows.Filter(new() { Has = Page.GetByText(name, new() { Exact = true }) });
        var form = Page.Locator("#library-recipe-form");
        var title = form.Locator("[name=name]");
        var weight = form.Locator("[name=finishedWeight]");
        var save = form.Locator("[type=submit]");
        await Expect(list).ToHaveTextAsync("No recipes saved yet.");
        await MarkDocumentAsync(Page);
        await title.FillAsync(name);
        await save.ClickAsync();
        await Expect(Page.Locator("#library-recipe-message")).ToHaveTextAsync("Choose ingredients and valid amounts.");
        await Expect(title).ToHaveValueAsync(name);
        await Expect(rows).ToHaveCountAsync(0);
        await Page.Locator("#library-recipe-search").FillAsync("olie");
        await PlaywrightMethodsHelper.ClickButtonAsync(Page, "Ekstra Jomfru Olivenolie (per 100 g)");
        await weight.FillAsync("200");
        await Expect(Page.Locator("#recipe-live-kcal")).ToHaveTextAsync("884 kcal");
        await Expect(Page.Locator("#recipe-live-fat")).ToHaveTextAsync("100 g");
        var before = DateTimeOffset.UtcNow;
        await save.ClickAsync();
        await Expect(row.Locator("strong")).ToHaveTextAsync(name);
        var after = DateTimeOffset.UtcNow;
        await Expect(row).ToBeVisibleAsync();
        await Expect(row).ToContainTextAsync("200 g meal");
        await Expect(row).ToContainTextAsync("884 kcal total");
        await Expect(Page.Locator("#library-recipe-message")).ToHaveTextAsync("Recipe saved.");
        await Expect(title).ToHaveValueAsync("");
        await Expect(Page.Locator("#recipe-live-kcal")).ToHaveTextAsync("0 kcal");
        var timestamp = await VerifyCreationAsync(row, before, after);
        var displayedCreation = await row.Locator("time").InnerTextAsync();
        await ExpectOriginalAsync(Page);

        await VerifyStoredAsync(name, timestamp, "200 g meal", "884 kcal total");
        await row.GetByText("Edit", new() { Exact = true }).ClickAsync();
        await Expect(weight).ToHaveValueAsync("200");
        await title.FillAsync(edited);
        await weight.FillAsync("150");
        await Page.Locator("#library-recipe-ingredients input").FillAsync("50");
        await Expect(Page.Locator("#recipe-live-weight")).ToHaveTextAsync("50 g");
        await Expect(Page.Locator("#recipe-live-kcal")).ToHaveTextAsync("442 kcal");
        await Expect(Page.Locator("#recipe-live-fat")).ToHaveTextAsync("50 g");
        await Expect(Page.Locator("#library-recipe-preview")).ToContainTextAsync("442 kcal total");
        await save.ClickAsync();
        var updated = IdentifiedRecipe(edited, timestamp);
        await Expect(updated).ToHaveCountAsync(1);
        await Expect(updated).ToBeVisibleAsync();
        await Expect(row).ToHaveCountAsync(0);
        await Expect(rows).ToHaveCountAsync(1);
        await Expect(updated.Locator("strong")).ToHaveTextAsync(edited);
        await Expect(updated).ToContainTextAsync("150 g meal · 442 kcal total · P 0 · C 0 · F 50");
        await Expect(updated.Locator("time")).ToHaveAttributeAsync("datetime", timestamp);
        await Expect(updated.Locator("time")).ToHaveTextAsync(displayedCreation);
        await ExpectOriginalAsync(Page);

        await Expect(Page.Locator("#recipe-live-weight")).ToHaveTextAsync("0 g");
        await Expect(Page.Locator("#library-recipe-heading")).ToHaveTextAsync("Create recipe");
        await VerifyStoredAsync(edited, timestamp, "150 g meal", "442 kcal total");
        await CheckCloneAsync(updated, edited);
        await ExpectOriginalAsync(Page);
        await Expect(updated).ToHaveCountAsync(1);
        await DeleteAsync(updated.GetByRole(AriaRole.Button, new() { Name = "Delete", Exact = true }));
        await Expect(updated).ToHaveCountAsync(0);
        await Expect(list).ToHaveTextAsync("No recipes saved yet.");
        await ExpectOriginalAsync(Page);
        var check = await Page.Context.NewPageAsync();
        try
        {
            await check.GotoAsync(BaseUrl + "/FoodLibrary/Recipes");
            await Expect(check.Locator("#library-recipe-list")).ToHaveTextAsync("No recipes saved yet.");
        }
        finally
        {
            await check.CloseAsync();
        }

        await ExpectOriginalAsync(Page);
    }

    /// <summary>Restricts destructive actions to the exact generated name and original creation instant.</summary>
    /// <param name="name">The unique recipe title including the test identifier.</param>
    /// <param name="timestamp">The previously verified machine-readable creation instant.</param>
    /// <returns>A live locator requiring both identifiers in the same row.</returns>
    private ILocator IdentifiedRecipe(string name, string timestamp)
    {
        var rows = Page.Locator("#library-recipe-list .library-item");
        var named = rows.Filter(new() { Has = Page.GetByText(name, new() { Exact = true }) });
        return named.Filter(new() { Has = Page.Locator($"time[datetime='{timestamp}']") });
    }

    /// <summary>Checks cloning and deletes only the new copy while the source remains visible.</summary>
    /// <param name="source">The previously verified original row.</param>
    /// <param name="name">The edited name of the source.</param>
    /// <returns>A task completed once the original is the only remaining recipe.</returns>
    private async Task CheckCloneAsync(ILocator source, string name)
    {
        await source.GetByRole(AriaRole.Button, new() { Name = "Clone" }).ClickAsync();
        var title = Page.Locator("#library-recipe-form [name=name]");
        await Expect(title).ToHaveValueAsync($"{name} – kopi");
        await Expect(Page.Locator("#library-recipe-form [name=finishedWeight]")).ToHaveValueAsync("");
        await Expect(Page.Locator("#recipe-live-kcal")).ToHaveTextAsync("442 kcal");
        var unique = $"Copy {Guid.NewGuid():N}";
        await title.FillAsync(unique);
        var before = DateTimeOffset.UtcNow;
        await Page.Locator("#library-recipe-clone").ClickAsync();
        var copyName = $"{unique} – kopi";
        var rows = Page.Locator("#library-recipe-list .library-item");
        var copy = rows.Filter(new() { Has = Page.GetByText(copyName, new() { Exact = true }) });
        await Expect(copy).ToContainTextAsync("Waiting for finished weight");
        var created = await VerifyCreationAsync(copy, before, DateTimeOffset.UtcNow);
        await Expect(rows).ToHaveCountAsync(2);
        await Expect(source).ToContainTextAsync("150 g meal");
        await ExpectOriginalAsync(Page);
        var target = IdentifiedRecipe(copyName, created);
        await Expect(target).ToHaveCountAsync(1);
        await DeleteAsync(target.GetByRole(AriaRole.Button, new() { Name = "Delete", Exact = true }));
        await Expect(rows).ToHaveCountAsync(1);
        await Expect(copy).ToHaveCountAsync(0);
        await Expect(source).ToBeVisibleAsync();
        await ExpectOriginalAsync(Page);
    }

    /// <summary>Reads the persisted recipe in a separate tab without replacing the editor document.</summary>
    /// <param name="name">Expected unique name.</param>
    /// <param name="timestamp">Original creation instant.</param>
    /// <param name="weight">Expected finished weight label.</param>
    /// <param name="energy">Expected total calories.</param>
    /// <returns>A task completed after checking the stored row.</returns>
    private async Task VerifyStoredAsync(string name, string timestamp, string weight, string energy)
    {
        var check = await Page.Context.NewPageAsync();
        try
        {
            await check.GotoAsync(BaseUrl + "/FoodLibrary/Recipes");
            var row = check.Locator("#library-recipe-list .library-item");
            await Expect(row.Locator("strong")).ToHaveTextAsync(name);
            await Expect(row.Locator("time")).ToHaveAttributeAsync("datetime", timestamp);
            await Expect(row).ToContainTextAsync(weight);
            await Expect(row).ToContainTextAsync(energy);
        }
        finally
        {
            await check.CloseAsync();
        }
    }

    /// <summary>Checks the stored instant and the Danish local date and minute including daylight saving.</summary>
    /// <param name="row">The newly created recipe.</param>
    /// <param name="before">UTC just before submission.</param>
    /// <param name="after">UTC after the recipe appeared.</param>
    /// <returns>The original machine-readable timestamp for subsequent comparisons.</returns>
    private async Task<string> VerifyCreationAsync(ILocator row, DateTimeOffset before, DateTimeOffset after)
    {
        var time = row.Locator("time");
        var timestamp = await time.GetAttributeAsync("datetime") ??
                        throw new AssertionException("Missing recipe timestamp.");
        var instant = DateTimeOffset.Parse(timestamp, System.Globalization.CultureInfo.InvariantCulture);
        Assert.That(instant, Is.InRange(before.AddMinutes(-1), after.AddMinutes(1)));
        var local = TimeZoneInfo.ConvertTime(instant, TimeZoneInfo.FindSystemTimeZoneById("Europe/Copenhagen"));
        // Use the browser's Danish punctuation, with the wall clock already converted by .NET.
        var display = await time.EvaluateAsync<string>("""
                                                       (_, date) => new Intl.DateTimeFormat('da-DK', {
                                                           dateStyle: 'short', timeStyle: 'short', timeZone: 'UTC'
                                                       }).format(new Date(date))
                                                       """,
            local.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture));
        await Expect(time).ToHaveTextAsync(display);
        await Expect(row).ToContainTextAsync($"Created {display} Copenhagen time");
        return timestamp;
    }

    /// <summary>Checks that invalid manual nutrition stays editable and a valid draft refreshes the preview.</summary>
    /// <returns>A task completed after applying the corrected nutrition.</returns>
    [Test]
    public async Task ManualNutritionClosesOnlyAfterValidInput()
    {
        await Page.GotoAsync(BaseUrl + "/FoodLibrary/Recipes");
        await Expect(Page.Locator("#library-recipe-list")).Not.ToBeEmptyAsync();
        await MarkDocumentAsync(Page);
        await Page.Locator("#food-manual").ClickAsync();
        var dialog = Page.Locator("#food-dialog");
        var apply = dialog.Locator("#food-add-ingredient");
        await FillFoodAsync(dialog, "Manual recipe");
        var amount = dialog.Locator("[name=grams]");
        await amount.FillAsync("0");
        await apply.ClickAsync();
        await Expect(dialog.Locator("#recipe-manual-warning")).ToContainTextAsync("Check the name");
        await Expect(dialog).ToBeVisibleAsync();
        await Expect(dialog.Locator("[name=name]")).ToHaveValueAsync("Manual recipe");
        await Expect(amount).ToHaveValueAsync("0");
        await amount.FillAsync("125");
        await SubmitAsync(dialog, apply);
        await Expect(Page.Locator("#recipe-live-weight")).ToHaveTextAsync("125 g");
        await Expect(Page.Locator("#recipe-live-kcal")).ToHaveTextAsync("100 kcal");
        await Expect(Page.Locator("#library-recipe-search")).ToBeDisabledAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "Edit nutrition for Manual recipe" }).ClickAsync();
        await Expect(amount).ToHaveValueAsync("125");
        await dialog.Locator("[name=kcal]").FillAsync("-1");
        await apply.ClickAsync();
        await Expect(dialog.Locator("#recipe-manual-warning")).ToContainTextAsync("Check the name");
        await Expect(dialog).ToBeVisibleAsync();
        await Expect(amount).ToHaveValueAsync("125");
        await Expect(Page.Locator("#recipe-live-kcal")).ToHaveTextAsync("100 kcal");
        await dialog.Locator("[name=kcal]").FillAsync("150");
        await SubmitAsync(dialog, apply);
        await Expect(Page.Locator("#recipe-live-kcal")).ToHaveTextAsync("150 kcal");
        await Expect(Page.Locator("#library-recipe-ingredients small")).ToContainTextAsync("150 kcal");
        await Page.Locator("#library-recipe-reset").ClickAsync();
        await Expect(Page.Locator("#library-recipe-search")).ToBeEnabledAsync();
        await Expect(Page.Locator("#recipe-live-weight")).ToHaveTextAsync("0 g");
        await ExpectOriginalAsync(Page);
    }
}