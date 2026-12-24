using static MomentumGroves.PlaywrightTests.Helper.MutationChecks;

namespace MomentumGroves.PlaywrightTests;

[TestFixture]
public class NutritionBreakTests : NutritionPageTest
{
    /// <summary>Checks each default holiday as today and again in a different year.</summary>
    /// <param name="monthDay">Recurring calendar key.</param>
    /// <returns>Completion of both holiday checks and the intervening ordinary assessment.</returns>
    [TestCase("12-24")]
    [TestCase("12-31")]
    [TestCase("01-01")]
    public async Task DefaultHolidaysRepeatEveryYear(string monthDay)
    {
        var holiday = "2026-" + monthDay;
        await Context.Clock.SetFixedTimeAsync(holiday + "T12:00:00Z");
        await SaveTargetsAsync("2025-12-01");
        await Page.GotoAsync(BaseUrl + "/Food");
        var date = Page.Locator("#selected-date");
        await Expect(date).ToHaveValueAsync(holiday);
        await ExpectEmptyDayOffAsync();
        await date.FillAsync(OrdinaryDay);
        await Expect(Page.Locator("#food-kcal")).ToHaveTextAsync("0 / 2,400");
        await date.FillAsync("2027-" + monthDay);
        await ExpectEmptyDayOffAsync();
    }

    /// <summary>Checks that Admin persists the chosen recurrence and leaves adjacent dates active.</summary>
    /// <param name="yearly">Whether the date should repeat next year.</param>
    /// <returns>Completion of the diary checks against the saved settings.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task CustomDatesRespectRecurrence(bool yearly)
    {
        await SaveTargetsAsync(PreviousDay);
        await Page.GotoAsync(BaseUrl + "/Admin");
        var form = Page.Locator("#nutrition-breaks");
        await Expect(form.Locator("button")).ToBeEnabledAsync();
        await form.Locator("[name=day]").FillAsync(OrdinaryDay);
        await form.Locator("[name=yearly]").SetCheckedAsync(yearly);
        await form.Locator("button").ClickAsync();
        await Expect(Page.Locator("#break-status")).ToHaveTextAsync("Saved.");

        await Page.GotoAsync(BaseUrl + "/Food");
        await ExpectEmptyDayOffAsync();
        var date = Page.Locator("#selected-date");
        await date.FillAsync(PreviousDay);
        await Expect(Page.Locator("#food-kcal")).ToHaveTextAsync("0 / 2,400");
        await date.FillAsync("2027-06-15");
        await Expect(date).ToHaveValueAsync("2027-06-15");
        await Expect(Page.Locator("#food-kcal")).ToHaveTextAsync(yearly ? "0 kcal" : "0 / 2,400");
    }

    /// <summary>Checks optional logging, flag precedence and the weekly numerator and target.</summary>
    /// <param name="flag">Diary flag to persist, or an empty string for an unflagged date.</param>
    /// <returns>Completion of the restored ordinary assessment.</returns>
    [TestCase("")]
    [TestCase("sick-day")]
    [TestCase("cheat-day")]
    public async Task ExcludedIntakeRemainsVisibleOutsideTheBalance(string flag)
    {
        const string active = "2026-12-23";
        await SaveTargetsAsync(active);
        await Page.GotoAsync(BaseUrl + "/Food");
        await Expect(Page.Locator("#meal-count")).ToHaveTextAsync("0 entries");
        await MarkDocumentAsync(Page);
        var date = Page.Locator("#selected-date");
        await date.FillAsync(active);
        await Expect(Page.Locator("#food-kcal")).ToHaveTextAsync("0 / 2,400");
        await LogDrinkAsync("Breakfast", "100");
        await Expect(Page.Locator("#food-kcal")).ToHaveTextAsync("100 / 2,400");
        await date.FillAsync("2026-12-24");
        await ExpectEmptyDayOffAsync();
        await LogDrinkAsync("Holiday drink", "200");
        if (flag.Length > 0)
        {
            var toggle = Page.Locator("#" + flag);
            await toggle.CheckAsync();
            await Expect(toggle).ToBeEnabledAsync();
            await Page.ReloadAsync();
            await Expect(toggle).ToBeCheckedAsync();
        }
        await Expect(Page.Locator("#food-kcal")).ToHaveTextAsync("200 kcal");
        await Expect(Page.Locator("#food-kcal")).ToHaveAttributeAsync("title", "Nutrition day off");
        await Expect(Page.Locator("#food-protein")).ToHaveTextAsync("10 g");
        await ExpectHolidayBalanceAsync();

        await date.FillAsync(active);
        await Expect(Page.Locator("#nutrition-day-notice")).ToBeHiddenAsync();
        await Expect(Page.Locator("#kcal-stat")).ToHaveTextAsync("100 / 2,400 kcal");
        await Expect(Page.Locator("#kcal-zone")).ToHaveTextAsync("Low");
        await Expect(Page.Locator("#kcal-remaining")).ToHaveTextAsync("2,300 kcal remaining");
        await Expect(Page.Locator("#balance-days")).ToHaveTextAsync("1 of 7 days");
    }

    /// <summary>Checks an empty diary without a target comparison.</summary>
    /// <returns>Completion of the notice and calorie checks.</returns>
    private async Task ExpectEmptyDayOffAsync()
    {
        await Expect(Page.Locator("#nutrition-day-notice")).ToContainTextAsync("Nutrition day off");
        await Expect(Page.Locator("#food-kcal")).ToHaveTextAsync("0 kcal");
    }

    /// <summary>Registers a drink with known nutrition per 100 ml on the selected date.</summary>
    /// <param name="name">Distinct diary entry name.</param>
    /// <param name="volume">Consumed millilitres.</param>
    /// <returns>Completion of the confirmed diary write.</returns>
    private async Task LogDrinkAsync(string name, string volume)
    {
        await Page.Locator("#open-drink").ClickAsync();
        var drink = Page.Locator("#drink-dialog");
        await drink.Locator("#drink-results button").Filter(new() { HasText = "Water" }).ClickAsync();
        await drink.Locator("#drink-name").FillAsync(name);
        await drink.Locator("#drink-ml").FillAsync(volume);
        await drink.Locator("#drink-kcal").FillAsync("100");
        await drink.Locator("#drink-protein").FillAsync("5");
        await SubmitAsync(drink, drink.Locator("[type=submit]"));
        await Expect(Page.Locator("#food-list .meal-row strong")).ToHaveTextAsync(name);
    }

    /// <summary>Checks the persisted holiday entry against the preceding day's contribution.</summary>
    /// <returns>Completion of the dashboard and weekly metric checks.</returns>
    private async Task ExpectHolidayBalanceAsync()
    {
        await Page.GotoAsync(BaseUrl);
        await Expect(Page.Locator("#home-meals strong")).ToHaveTextAsync("Holiday drink");
        await Expect(Page.Locator("#kcal-stat")).ToHaveTextAsync("200 kcal");
        await Expect(Page.Locator("#kcal-zone")).ToHaveTextAsync("");
        await Expect(Page.Locator("#kcal-remaining")).ToHaveTextAsync("");
        await Expect(Page.Locator("#week-chart .bar-difference").Last).ToHaveTextAsync("Off");
        await Expect(Page.Locator("#balance-days")).ToHaveTextAsync("1 of 6 days · 1 excluded day");
        var totals = Page.Locator("#balance-actual");
        await Expect(totals).ToHaveTextAsync("Logged: 100 kcal · Target for 1 days: 2,400 kcal");
        await Expect(Page.Locator("#balance-total")).ToHaveTextAsync("−2,300 kcal");
        await Page.Locator("#balance-metric").SelectOptionAsync("protein");
        await Expect(totals).ToHaveTextAsync("Logged: 5 g · Target for 1 days: 120 g");
    }
}
