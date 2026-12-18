using Microsoft.Playwright;

namespace MomentumGroves.PlaywrightTests;

[TestFixture]
public class Tests : IsolatedPageTest
{
    /// <summary>
    /// Verifies that the dashboard shows the fat range for a saved target and can close the dialog.
    /// </summary>
    /// <returns>A task that completes after checking the range and the closed dialog.</returns>
    [Test]
    public async Task DashboardShowsNutritionRangesAndLetsTheUserCloseThem()
    {
        var savedTargets = await Page.Context.APIRequest.PutAsync($"{BaseUrl}/api/momentum-data/sunhed.goal.v1", new()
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
        await Page.GotoAsync(BaseUrl);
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
}
