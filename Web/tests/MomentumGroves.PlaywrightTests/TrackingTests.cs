using Microsoft.Playwright;
using MomentumGroves.PlaywrightTests.Helper;
using static MomentumGroves.PlaywrightTests.Helper.MutationChecks;

namespace MomentumGroves.PlaywrightTests;

[TestFixture]
public class TrackingTests : NutritionPageTest
{
    /// <summary>Checks same-date edits, skipped days, milestones, chart points and deletion.</summary>
    /// <returns>A task completed when the weight history and chart are empty again.</returns>
    [Test]
    public async Task WeighInsRefreshHistoryTrendAndGoal()
    {
        var profile = await Page.Context.APIRequest.PutAsync(BaseUrl + "/api/momentum-data/sunhed.profile.v1", new()
        {
            DataObject = new { includeBmi = true, height = 200, weight = 84 }
        });
        await Expect(profile).ToBeOKAsync();
        await Page.GotoAsync(BaseUrl + "/WeightTracking");
        var history = Page.Locator("#weight-history");
        await Expect(history).ToHaveTextAsync("No entries yet.");
        var bmi = Page.Locator("#weight-bmi .bmi-number");
        await Expect(bmi).ToHaveTextAsync("21.00");
        await MarkDocumentAsync(Page);
        var form = Page.Locator("#weight-form");
        var weight = form.Locator("[name=weight]");
        var save = form.Locator("[type=submit]");
        await weight.FillAsync("82");
        await save.ClickAsync();
        await ExpectWeightAsync("82");
        await Expect(bmi).ToHaveTextAsync("20.50");
        await Expect(Page.Locator("#weight-forecast")).ToHaveTextAsync("No active goal");
        var milestone = Page.Locator("#weight-milestone-form");
        await milestone.Locator("[name=milestone]").FillAsync("78");
        await milestone.Locator("[type=submit]").ClickAsync();
        await Expect(Page.Locator("#weight-milestone-enabled")).ToBeCheckedAsync();
        var remaining = Page.Locator("#weight-milestone-detail");
        await Expect(remaining).ToHaveTextAsync("4 kg remaining to milestone");
        await Expect(Page.Locator(".weight-chart-goal-label")).ToHaveTextAsync("Target: 78 kg");
        await Expect(Page.Locator("#weight-forecast")).ToHaveTextAsync("Cannot estimate yet");
        await Expect(Page.Locator("#weight-forecast-detail")).ToContainTextAsync("6 weigh-ins");
        await Page.Locator("#weight-milestone-enabled").UncheckAsync();
        await Expect(remaining).ToHaveTextAsync("Enable to track your milestone");
        await Expect(Page.Locator(".weight-chart-goal-label")).ToHaveCountAsync(0);
        await milestone.Locator("[name=milestone]").FillAsync("77");
        await milestone.Locator("[type=submit]").ClickAsync();
        await Expect(remaining).ToHaveTextAsync("5 kg remaining to milestone");
        await Expect(Page.Locator(".weight-chart-goal-label")).ToHaveTextAsync("Target: 77 kg");
        await history.GetByText("Edit").ClickAsync();
        await weight.FillAsync("80");
        await save.ClickAsync();
        await ExpectWeightAsync("80");
        await Expect(bmi).ToHaveTextAsync("20.00");
        await Expect(remaining).ToHaveTextAsync("3 kg remaining to milestone");
        await form.Locator("[value=skipped]").CheckAsync();
        await Expect(weight).ToBeDisabledAsync();
        await save.ClickAsync();
        await Expect(history).ToContainTextAsync("Not weighed");
        await Expect(bmi).ToHaveTextAsync("21.00");
        await Expect(Page.Locator("#weight-latest-date")).ToHaveTextAsync("No weigh-ins yet");
        await Expect(Page.Locator("#weight-trend")).ToHaveTextAsync("–");
        await Expect(Page.Locator("#weight-chart")).ToHaveTextAsync("No weigh-ins in the selected month.");
        await form.Locator("[value=weighed]").CheckAsync();
        await weight.FillAsync("79");
        await save.ClickAsync();
        await ExpectWeightAsync("79");
        await Expect(bmi).ToHaveTextAsync("19.75");
        await Expect(remaining).ToHaveTextAsync("2 kg remaining to milestone");
        await DeleteAsync(form.Locator("#weight-delete"));
        await Expect(history).ToHaveTextAsync("No entries yet.");
        await Expect(weight).ToHaveValueAsync("");
        await Expect(bmi).ToHaveTextAsync("21.00");
        await Expect(Page.Locator("#weight-bmi .bmi-source")).ToContainTextAsync("Saved calculator weight");
        await Expect(Page.Locator("#weight-latest")).ToHaveTextAsync("–");
        await Expect(Page.Locator("#weight-trend")).ToHaveTextAsync("–");
        await Expect(Page.Locator("#weight-chart svg")).ToHaveCountAsync(0);
        await Expect(Page.Locator("#weight-latest-date")).ToHaveTextAsync("No weigh-ins yet");
        await Expect(Page.Locator("#weight-chart")).ToHaveTextAsync("No weigh-ins in the selected month.");
        await ExpectOriginalAsync(Page);
    }

    /// <summary>Checks the only recorded measurement and its trend in every dependent display.</summary>
    /// <param name="value">Expected kilograms.</param>
    /// <returns>A task completed once the chart and summary agree with the history.</returns>
    private async Task ExpectWeightAsync(string value)
    {
        await Expect(Page.Locator("#weight-history td:nth-child(2)")).ToHaveTextAsync($"{value} kg");
        await Expect(Page.Locator("#weight-latest-date"))
            .ToHaveTextAsync(await Page.Locator("#weight-history td:first-child").InnerTextAsync());
        await Expect(Page.Locator("#weight-latest")).ToHaveTextAsync($"{value} kg");
        await Expect(Page.Locator("#weight-trend")).ToHaveTextAsync($"{value} kg");
        await Expect(Page.Locator(".weight-chart-measured"))
            .ToHaveAttributeAsync("aria-label", new Regex($"measured {value} kilogram$"));
        await Expect(Page.Locator(".weight-chart-trend"))
            .ToHaveAttributeAsync("aria-label", new Regex($"trend {value} kilogram$"));
    }

    /// <summary>Checks target edits, diary progress and dashboard totals when switching dates.</summary>
    /// <returns>A task completed after checking the diary and recent meals for the selected day.</returns>
    [Test]
    public async Task SavedTargetsRefreshCalculationAndApplyToDiary()
    {
        await Page.GotoAsync(BaseUrl + "/BodyMetrics");
        var form = Page.Locator("#calculator-form");
        await Expect(form).ToHaveJSPropertyAsync("inert", false);
        await Expect(Page.Locator("#selected-date")).ToHaveValueAsync(OrdinaryDay);
        await MarkDocumentAsync(Page);
        await form.Locator("[name=weight]").FillAsync("100");
        await form.Locator("[name=targetWeight]").FillAsync("85");
        await form.Locator("[name=height]").FillAsync("180");
        await form.Locator("[name=age]").FillAsync("30");
        await form.Locator("[name=sex]").SelectOptionAsync("male");
        await form.Locator("[name=includeBmi]").CheckAsync();
        await Expect(Page.Locator("#calculator-bmi .bmi-number")).ToHaveTextAsync("30.86");
        await form.Locator("[name=proteinFactor]").FillAsync("1.6");
        await form.Locator("[name=fatPercent]").FillAsync("30");
        var deficit = form.Locator("[name=deficit]");
        await deficit.FillAsync("0");
        var target = Page.Locator("#calc-kcal");
        await Expect(target).ToHaveTextAsync("2,376 kcal");
        await Expect(Page.Locator("#calc-bmr")).ToHaveTextAsync("1,980 kcal");
        await Expect(Page.Locator("#calc-fat")).ToHaveTextAsync("79 g");
        await Expect(Page.Locator("#calc-carbs")).ToHaveTextAsync("280 g");
        var save = form.Locator("[type=submit]");
        var status = Page.Locator("#calculator-message");
        await save.ClickAsync();
        await Expect(status).ToContainTextAsync("Nutrition targets saved from");
        await deficit.FillAsync("300");
        await Expect(status).ToHaveTextAsync("Changes have not been saved yet.");
        await Expect(target).ToHaveTextAsync("2,076 kcal");
        await Expect(Page.Locator("#calc-fat")).ToHaveTextAsync("69 g");
        await Expect(Page.Locator("#calc-protein")).ToHaveTextAsync("136 g");
        await Expect(Page.Locator("#calc-carbs")).ToHaveTextAsync("228 g");
        await Expect(Page.Locator("#calc-maintenance")).ToHaveTextAsync("2,376 kcal");
        await Expect(Page.Locator("#calc-explanation")).ToContainTextAsync("300 kcal deficit");
        await Expect(Page.Locator("#macro-fat")).ToHaveAttributeAsync("title", "fat: 621 kcal (30 %)");
        await save.ClickAsync();
        await Expect(status).ToContainTextAsync("Nutrition targets saved from");
        await ExpectOriginalAsync(Page);
        await Page.GotoAsync(BaseUrl + "/WeightTracking");
        await Expect(Page.Locator("#weight-final-goal")).ToHaveTextAsync("85 kg");
        await Expect(Page.Locator("#weight-final-selected")).ToHaveTextAsync("Tracking");
        await Expect(Page.Locator("#weight-bmi .bmi-number")).ToHaveTextAsync("30.86");
        await Page.GotoAsync(BaseUrl);
        await Expect(Page.Locator("#fiber-diary-link")).ToBeVisibleAsync();
        await Page.Locator("#fiber-diary-link").ClickAsync();
        await Expect(Page.Locator("#food-kcal")).ToHaveTextAsync("0 / 2,076");
        await Expect(Page.Locator("#food-fat")).ToHaveTextAsync("0 / 69 g");
        await AddDressingAsync();
        await CheckRecentMealsAsync();
    }

    /// <summary>Checks that logging newly saved oil changes unspecified intake to a known zero fibre intake.</summary>
    /// <returns>A task completed after logging a quarter of the seeded food's reference amount.</returns>
    private async Task AddDressingAsync()
    {
        await MarkDocumentAsync(Page);
        await Expect(Page.Locator("#food-fiber")).ToHaveTextAsync("Not specified");
        await Page.Locator("#open-food").ClickAsync();
        var dialog = Page.Locator("#food-dialog");
        await dialog.Locator("[data-food-source=library]").ClickAsync();
        await dialog.Locator("#food-search").FillAsync("olie");
        await dialog.Locator("#food-search-results button").ClickAsync();
        await dialog.Locator("[name=grams]").FillAsync("25");
        await Expect(dialog.Locator("[name=kcal]")).ToHaveValueAsync("221");
        await dialog.Locator("#food-add-ingredient").ClickAsync();
        await dialog.Locator("#food-meal-name").FillAsync("Dressing");
        await SubmitAsync(dialog, dialog.Locator("#food-save-meal"));
        await Expect(Page.Locator("#food-kcal")).ToHaveTextAsync("221 / 2,076");
        await Expect(Page.Locator("#food-fat")).ToHaveTextAsync("25 / 69 g");
        await Expect(Page.Locator("#food-fiber")).ToHaveTextAsync("0 / 30 g");
        await Expect(Page.Locator("#meal-count")).ToHaveTextAsync("1 entries");
        await Expect(Page.Locator("#food-kcal-bar")).ToHaveAttributeAsync("style", new Regex(@"width:\s*10[.]64"));
        await Expect(Page.Locator("#food-fat-bar")).ToHaveAttributeAsync("style", new Regex(@"width:\s*36[.]23"));
        await ExpectOriginalAsync(Page);
    }

    /// <summary>Checks the dashboard remaining calories and recent meals when changing dates.</summary>
    /// <returns>A task completed after restoring today's meal and calorie balance.</returns>
    private async Task CheckRecentMealsAsync()
    {
        await Page.GotoAsync(BaseUrl);
        await Expect(Page.Locator("#kcal-remaining")).ToHaveTextAsync("1,855 kcal remaining");
        await MarkDocumentAsync(Page);
        await ExpectDashboardIntakeAsync();
        await Page.Locator("[data-open-meals]").ClickAsync();
        var recent = Page.Locator("#home-meals-dialog");
        await Expect(recent).ToBeVisibleAsync();
        await Expect(recent.Locator("strong")).ToHaveTextAsync("Dressing");
        await Expect(recent.Locator(".tag")).ToHaveTextAsync("221 kcal");
        await recent.Locator("[data-close-dialog]").ClickAsync();
        await Expect(recent).ToBeHiddenAsync();
        await Page.Locator("#selected-date").FillAsync(PreviousDay);
        await Expect(Page.Locator("#home-meals")).ToHaveTextAsync("No meals logged for this date.");
        await Expect(Page.Locator("#kcal-remaining")).ToBeEmptyAsync();
        await Expect(Page.Locator("#balance-days")).ToHaveTextAsync("0 of 7 days");
        await Expect(Page.Locator("#balance-actual")).ToHaveTextAsync("No logged days yet");
        await Expect(Page.Locator("#balance-total")).ToHaveTextAsync("–");
        await Expect(Page.Locator("#week-chart .bar-number").Last).ToHaveTextAsync("0");
        await Expect(Page.Locator(".balance-zone-active")).ToHaveCountAsync(0);
        await Page.Locator("#select-today").ClickAsync();
        await Expect(Page.Locator("#home-meals strong")).ToHaveTextAsync("Dressing");
        await ExpectDashboardIntakeAsync();
        await ExpectOriginalAsync(Page);
    }

    /// <summary>Checks today's intake cards, weekly chart and balance for one recorded meal.</summary>
    /// <returns>A task completed once the dependent dashboard sections agree.</returns>
    private async Task ExpectDashboardIntakeAsync()
    {
        await Expect(Page.Locator("#kcal-stat")).ToHaveTextAsync("221 / 2,076 kcal");
        await Expect(Page.Locator("#fat-stat")).ToHaveTextAsync("25 / 69 g");
        await Expect(Page.Locator("#kcal-remaining")).ToHaveTextAsync("1,855 kcal remaining");
        await Expect(Page.Locator("#fat-remaining")).ToHaveTextAsync("44 g remaining");
        await Expect(Page.Locator("#fiber-stat")).ToHaveTextAsync("0 / 30 g");
        await Expect(Page.Locator("#fiber-remaining")).ToHaveTextAsync("30 g remaining");
        await Expect(Page.Locator("#fiber-diary-link")).ToBeHiddenAsync();
        await Expect(Page.Locator("#week-chart .bar-number").Last).ToHaveTextAsync("221");
        await Expect(Page.Locator("#balance-days")).ToHaveTextAsync("1 of 7 days");
        await Expect(Page.Locator("#balance-actual"))
            .ToHaveTextAsync("Logged: 221 kcal · Target for 1 days: 2,076 kcal");
        await Expect(Page.Locator("#balance-total")).ToHaveTextAsync("−1,855 kcal");
        await Expect(Page.Locator("#balance-status")).ToHaveTextAsync("Moderate deficit");
        await Expect(Page.Locator(".balance-zone-active strong")).ToHaveTextAsync("Moderate deficit");
    }

    /// <summary>Checks both inclusive weight bounds and rejects a value above the supported range.</summary>
    /// <returns>Completion of the persisted same-day replacement check.</returns>
    [Test]
    public async Task SupportedWeightEndpointsPersistWithoutDuplicateDays()
    {
        await Page.GotoAsync(BaseUrl + "/WeightTracking");
        await Expect(Page.Locator("#weight-history")).ToHaveTextAsync("No entries yet.");
        var form = Page.Locator("#weight-form");
        var input = form.Locator("[name=weight]");
        var save = form.Locator("[type=submit]");
        await input.FillAsync("20");
        await save.ClickAsync();
        await ExpectWeightAsync("20");
        await input.FillAsync("500");
        await save.ClickAsync();
        await ExpectWeightAsync("500");
        await input.FillAsync("500.1");
        await save.ClickAsync();
        await ExpectWeightAsync("500");
        await Page.ReloadAsync();
        await ExpectWeightAsync("500");
    }
}
