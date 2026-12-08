// Playwright is reserved for the project owner to learn and practice.
// Coding agents must not add, edit, remove, or run Playwright tests.

using Microsoft.Playwright;
using MomentumGroves.PlaywrightTests.Helper;

namespace MomentumGroves.PlaywrightTests;

[TestFixture]
public class Tests : PageTest
{
    private SqliteWebHost _host = null!;

    /// <summary>
    /// Starts a fresh SQLite host for the current browser test.
    /// </summary>
    /// <returns>A task that completes once the host is listening.</returns>
    [SetUp]
    public async Task StartWebHost()
    {
        _host = await SqliteWebHost.StartAsync();
    }

    /// <summary>
    /// Removes the test's temporary host and all data it created.
    /// </summary>
    [TearDown]
    public void StopWebHost()
    {
        _host?.Dispose();
    }

    /// <summary>
    /// Verifies that the dashboard shows the fat range for a saved target and can close the dialog.
    /// </summary>
    /// <returns>A task that completes after checking the range and the closed dialog.</returns>
    [Test]
    public async Task DashboardShowsNutritionRangesAndLetsTheUserCloseThem()
    {
        var savedTargets = await Page.Context.APIRequest.PutAsync($"{_host.BaseUrl}/api/momentum-data/sunhed.goal.v1", new()
        {
            DataObject = new
            {
                byDate = new Dictionary<string, object>
                {
                    ["2000-01-01"] = new
                    {
                        profile = new { targetWeight = 80 },
                        goals = new { kcal = 2400, protein = 120, carbs = 300, fat = 80, fiber = 30 }
                    }
                }
            }
        });
        await Expect(savedTargets).ToBeOKAsync();
        await Page.GotoAsync(_host.BaseUrl);
        await Expect(Page.GetByRole(AriaRole.Heading, new()
        {
            Name = "Your daily overview"
        })).ToBeVisibleAsync();

        // Wait for the dashboard to render its training section after loading its data.
        // The page wires up the nutrition ranges buttons in the same initialization step.
        await Expect(Page.Locator("#home-workouts")).Not.ToBeEmptyAsync();

        // Open the ranges from the Fat card. Each nutrient card has the same button label,
        // so scope the search to the card the user would click.
        var fatCard = Page.Locator(".dashboard-nutrition > section").Filter(new()
        {
            Has = Page.GetByText("FAT", new()
            {
                Exact = true
            })
        });

        var openRanges = fatCard.GetByRole(AriaRole.Button, new()
        {
            Name = "View nutrition ranges"
        });
        await openRanges.ClickAsync();

        // Verify that the dialog opened and shows the expected range for the saved fat target.
        var ranges = Page.GetByRole(AriaRole.Dialog, new()
        {
            Name = "Your daily nutrition ranges"
        });
        await Expect(ranges).ToBeVisibleAsync();

        var fatRow = ranges.GetByRole(AriaRole.Row).Filter(new()
        {
            Has = Page.GetByRole(AriaRole.Cell, new()
            {
                Name = "Fat", Exact = true
            })
        });

        await Expect(fatRow.GetByRole(AriaRole.Cell, new()
        {
            Name = "72–88 g", Exact = true
        })).ToBeVisibleAsync();

        // Close the dialog using its close button and confirm the dashboard control is visible again.
        await ranges.GetByRole(AriaRole.Button, new()
        {
            Name = "Close nutrition ranges"
        }).ClickAsync();

        await Expect(ranges).ToBeHiddenAsync();
        await Expect(openRanges).ToBeVisibleAsync();
    }

    /// <summary>
    /// Testing To navigate to My Recipes => Create a recipe => Save it. Removes it in another test or it cannot be
    /// observed otherwise it works
    /// </summary>
    [Test]
    public async Task DashboardShowsNutritinRangesAndLetsTheUserCloseThem()
    {
        await Page.GotoAsync(_host.BaseUrl);

        // Making sure page is loaded in.
        await Expect(Page.GetByRole(AriaRole.Heading, new()
        {
            Name = "Your daily overview"
        })).ToBeVisibleAsync();

        // Readable and better named functionality names
        await PlaywrightMethodsHelper.ClickMenuAsync(Page, "Food Library");
        await PlaywrightMethodsHelper.ClickLinkAsync(Page, "My Recipes");
        await PlaywrightMethodsHelper.WriteDialogAsync(Page, "Recipe name", "Test");
        await PlaywrightMethodsHelper.WriteDialogAsync(Page, "Find an ingredient in My Foods", "olie", AriaRole.Searchbox);
        await PlaywrightMethodsHelper.ClickButtonAsync(Page, "Ekstra Jomfru Olivenolie (per 100 g)");
        await PlaywrightMethodsHelper.WriteDialogAsync(Page, "Meal weight (g)", "200");
        await PlaywrightMethodsHelper.ClickButtonAsync(Page, "Save recipe");

        await PlaywrightMethodsHelper.VerifyStatusAsync(Page, "Recipe saved.");
    }
}
