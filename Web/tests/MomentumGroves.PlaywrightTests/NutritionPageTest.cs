using Microsoft.Playwright;

namespace MomentumGroves.PlaywrightTests;

public abstract class NutritionPageTest : IsolatedPageTest
{
    protected const string OrdinaryDay = "2026-06-15";
    protected const string PreviousDay = "2026-06-14";

    /// <summary>Keeps the local calendar independent of the browser host's timezone.</summary>
    /// <returns>Inherited context settings with the diary timezone fixed to UTC.</returns>
    public override BrowserNewContextOptions ContextOptions()
    {
        var options = base.ContextOptions();
        options.TimezoneId = "UTC";
        return options;
    }

    /// <summary>Sets today for every tab before the diary, fibre start or calculator initializes.</summary>
    /// <returns>Completion of the browser clock change. Timers continue running.</returns>
    [SetUp]
    public async Task SetNutritionDateAsync()
    {
        await Context.Clock.SetFixedTimeAsync(OrdinaryDay + "T12:00:00Z");
    }

    /// <summary>Seeds a dated calculator snapshot on the isolated SQLite host.</summary>
    /// <param name="effectiveDate">First day covered by the target.</param>
    /// <returns>Completion of the confirmed target write.</returns>
    protected async Task SaveTargetsAsync(string effectiveDate)
    {
        var savedTargets = await Context.APIRequest.PutAsync($"{BaseUrl}/api/momentum-data/sunhed.goal.v1", new()
        {
            DataObject = new
            {
                byDate = new Dictionary<string, object>
                {
                    [effectiveDate] = new
                    {
                        profile = new { targetWeight = 80 },
                        goals = new { kcal = 2400, protein = 120, carbs = 300, fat = 80, fiber = 30 }
                    }
                }
            }
        });
        await Expect(savedTargets).ToBeOKAsync();
    }
}
