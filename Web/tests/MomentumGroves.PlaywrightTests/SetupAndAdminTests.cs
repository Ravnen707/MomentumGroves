using Microsoft.Playwright;
using static MomentumGroves.PlaywrightTests.Helper.MutationChecks;

namespace MomentumGroves.PlaywrightTests;

[TestFixture]
public class SetupAndAdminTests : PageTest
{
    /// <summary>Checks that first-run setup replaces the missing database list with navigation to the prepared app.</summary>
    /// <returns>A task completed after reaching the initialized dashboard.</returns>
    [Test]
    public async Task FirstRunCreatesBothLocalDatabases()
    {
        using var host = await SqliteWebHost.StartAsync(seed: false);
        await Page.GotoAsync(host.BaseUrl);
        await Expect(Page.Locator("#database-setup-missing code"))
            .ToHaveTextAsync(new[] { "momentum.db", "food_and_recipes.db" });
        await Page.Locator("#database-setup-confirm").ClickAsync();
        await Expect(Page.Locator("#database-setup-description"))
            .ToContainTextAsync("Both local SQLite databases are ready.");
        await Expect(Page.Locator("#database-setup-form")).ToHaveCountAsync(0);
        await Page.GetByRole(AriaRole.Link, new() { Name = "Continue to dashboard" }).ClickAsync();
        await Expect(Page.Locator("#home-workouts")).Not.ToBeEmptyAsync();
        await Expect(Page.Locator("#database-setup-overlay")).ToHaveCountAsync(0);
    }

    /// <summary>Checks the Frida prompt and refreshed status without contacting DTU or installing a dataset.</summary>
    /// <returns>A task completed when the version and food count reflect the installation response.</returns>
    [Test]
    public async Task FridaConfirmationRefreshesInstalledVersionAndFoodCount()
    {
        using var host = await SqliteWebHost.StartAsync();
        var installed = false;
        await Page.RouteAsync("**/Admin/api/status", route => route.FulfillAsync(new()
        {
            Json = installed ? new { version = "2", foodCount = 200 } : new { version = "1", foodCount = 100 }
        }));
        await Page.RouteAsync("**/Admin/api/check", route => route.FulfillAsync(new()
        {
            Json = new
            {
                success = true, message = "Available", installedVersion = "1", updateAvailable = true,
                latest = new { articleId = 42, version = "2", title = "Sample", fileName = "sample.xlsx" }
            }
        }));
        await Page.RouteAsync("**/Admin/api/install", route =>
        {
            using var body = System.Text.Json.JsonDocument.Parse(route.Request.PostData ?? "{}");
            var request = body.RootElement;
            installed = route.Request.Method == "POST" && request.TryGetProperty("articleId", out var article) &&
                        article.GetInt64() == 42 &&
                        request.TryGetProperty("version", out var release) && release.GetString() == "2";
            return route.FulfillAsync(new() { Json = new { success = installed, message = "Installation response" } });
        });
        await Page.GotoAsync(host.BaseUrl + "/Admin");
        var version = Page.Locator("#installed-version");
        var count = Page.Locator("#food-count");
        await Expect(version).ToHaveTextAsync("Version 1");
        await Expect(count).ToHaveTextAsync("100");
        await MarkDocumentAsync(Page);
        var check = Page.Locator("#check-button");
        var prompt = Page.Locator("#update-prompt");
        await check.ClickAsync();
        await Expect(prompt).ToContainTextAsync("sample.xlsx");
        await Page.Locator("#cancel-button").ClickAsync();
        await Expect(prompt).ToBeHiddenAsync();
        await Expect(version).ToHaveTextAsync("Version 1");
        await check.ClickAsync();
        await Page.Locator("#install-button").ClickAsync();
        await Expect(version).ToHaveTextAsync("Version 2");
        await Expect(count).ToHaveTextAsync("200");
        await Expect(prompt).ToBeHiddenAsync();
        await Expect(Page.Locator("#loading")).ToBeHiddenAsync();
        await Expect(check).ToBeEnabledAsync();
        await ExpectOriginalAsync(Page);
    }
}