using System.Collections.Concurrent;
using Microsoft.Playwright;
using MomentumGroves.PlaywrightTests.Helper;

namespace MomentumGroves.PlaywrightTests;

[TestFixture]
public class CalculatorTestModeTests : PageTest
{
    private SqliteWebHost _host = null!;

    /// <summary>
    /// Starts the app with temporary SQLite databases for the calculator tests.
    /// </summary>
    /// <returns>A task that completes when the isolated app is ready.</returns>
    [OneTimeSetUp]
    public async Task StartWebHost()
    {
        _host = await SqliteWebHost.StartAsync();
    }

    /// <summary>
    /// Stops the isolated app and removes its temporary databases.
    /// </summary>
    [OneTimeTearDown]
    public void StopWebHost()
    {
        _host?.Dispose();
    }

    /// <summary>
    /// Opens the example calculator from the dashboard and checks its starting values and results.
    /// </summary>
    /// <returns>A task that completes after the example fields and results have been verified.</returns>
    [Test]
    public async Task CalculationTestShowsExampleFieldsAndResults()
    {
        await OpenCalculatorFromDashboardAsync();
        var testForm = Page.Locator("#test-calculator-form");
        await Expect(testForm).ToBeHiddenAsync();

        // Open the example form and check each starting value before changing any inputs.
        await PlaywrightMethodsHelper.ClickButtonAsync(Page, "Calculation test");
        await Expect(testForm).ToBeVisibleAsync();
        await Expect(Page.Locator("#saved-calculator")).ToBeHiddenAsync();
        await Expect(Page.Locator("#calculation-test-toggle")).ToHaveAttributeAsync("aria-expanded", "true");

        await Expect(testForm.GetByRole(AriaRole.Textbox, new()
        {
            Name = "Current weight (kg)"
        })).ToHaveValueAsync("100");

        await Expect(testForm.GetByRole(AriaRole.Textbox, new()
        {
            Name = "Target weight (kg)"
        })).ToHaveValueAsync("85");

        await Expect(testForm.GetByRole(AriaRole.Textbox, new()
        {
            Name = "Height (cm)"
        })).ToHaveValueAsync("180");

        await Expect(testForm.GetByRole(AriaRole.Textbox, new()
        {
            Name = "Age (years)"
        })).ToHaveValueAsync("30");
        await Expect(testForm.GetByLabel("Calculation formula")).ToHaveValueAsync("male");
        await Expect(testForm.GetByRole(AriaRole.Checkbox, new()
        {
            Name = "Include BMI"
        })).Not.ToBeCheckedAsync();

        await Expect(testForm.GetByRole(AriaRole.Checkbox, new()
        {
            Name = "Include training"
        })).ToBeCheckedAsync();

        await Expect(testForm.GetByRole(AriaRole.Textbox, new()
        {
            Name = "Training sessions per week"
        })).ToHaveValueAsync("3");
        await Expect(testForm.GetByRole(AriaRole.Spinbutton, new() { Name = "Daily calorie deficit (kcal)" }))
            .ToHaveValueAsync("0");
        await Expect(testForm.GetByRole(AriaRole.Textbox, new()
        {
            Name = "Protein per kg of target weight (g)"
        })).ToHaveValueAsync("1.6");

        await Expect(testForm.GetByRole(AriaRole.Textbox, new()
        {
            Name = "Calories from fat (%)"
        })).ToHaveValueAsync("30");

        // Verify the example results appear without submitting the form.
        await Expect(Page.Locator("#test-calc-bmr")).ToHaveTextAsync("1,980 kcal");
        await Expect(Page.Locator("#test-calc-maintenance")).ToHaveTextAsync("2,673 kcal");
        await Expect(Page.Locator("#test-calc-kcal")).ToHaveTextAsync("2,673 kcal");
        var bodyFat = testForm.Locator("[name=bodyFatPercent]");
        var originalFat = await bodyFat.InputValueAsync();
        foreach (var invalid in new[] { "0", "-1", "100" })
        {
            await bodyFat.FillAsync(invalid);
            await Expect(Page.Locator("#test-calc-kcal")).ToHaveTextAsync("–");
        }

        await bodyFat.FillAsync(originalFat);
        await Expect(Page.Locator("#test-calc-kcal")).ToHaveTextAsync("2,673 kcal");
        await Expect(Page.Locator("#test-calc-protein")).ToHaveTextAsync("136 g");
        await Expect(Page.Locator("#test-calc-carbs")).ToHaveTextAsync("332 g");
        await Expect(Page.Locator("#test-calc-fat")).ToHaveTextAsync("89 g");
        await Expect(Page.Locator("#test-calc-loss")).ToHaveTextAsync("—");
        await Expect(Page.Locator("#test-calculator-bmi")).ToBeHiddenAsync();
    }

    /// <summary>
    /// Checks that edits to the example fields update the results, training estimate and optional BMI display.
    /// </summary>
    /// <returns>A task that completes after the live results and toggles have been verified.</returns>
    [Test]
    public async Task EditingCalculationTestFieldsUpdatesResultsAndOptionalSections()
    {
        await OpenCalculatorFromDashboardAsync();
        await PlaywrightMethodsHelper.ClickButtonAsync(Page, "Calculation test");
        var testForm = Page.Locator("#test-calculator-form");

        // Edit the example fields using both decimal separators. The results update as each field changes.
        await PlaywrightMethodsHelper.WriteDialogAsync(Page, "Current weight (kg)", "80,0");
        await PlaywrightMethodsHelper.WriteDialogAsync(Page, "Target weight (kg)", "70.0");
        await PlaywrightMethodsHelper.WriteDialogAsync(Page, "Height (cm)", "170");
        await PlaywrightMethodsHelper.WriteDialogAsync(Page, "Age (years)", "40");
        await testForm.GetByLabel("Calculation formula").SelectOptionAsync("female");
        await PlaywrightMethodsHelper.WriteDialogAsync(Page, "Training sessions per week", "7");
        await testForm.GetByRole(AriaRole.Spinbutton, new() { Name = "Daily calorie deficit (kcal)" }).FillAsync("300");
        await testForm.GetByRole(AriaRole.Spinbutton, new() { Name = "Body fat (%)" }).FillAsync("25");
        await PlaywrightMethodsHelper.WriteDialogAsync(Page, "Protein per kg of target weight (g)", "1,5");
        await PlaywrightMethodsHelper.WriteDialogAsync(Page, "Calories from fat (%)", "25");
        await Expect(Page.Locator("#test-calc-maintenance")).ToHaveTextAsync("2,327 kcal");
        await Expect(Page.Locator("#test-calc-explanation")).ToContainTextAsync("7 training sessions/week");

        // Turn training off and verify the results now use the sedentary activity factor.
        await testForm.GetByRole(AriaRole.Checkbox, new()
        {
            Name = "Include training"
        }).UncheckAsync();
        await Expect(Page.Locator("#test-training-settings")).ToBeHiddenAsync();
        await Expect(Page.Locator("#test-calc-explanation")).ToContainTextAsync("Sedentary");
        await Expect(Page.Locator("#test-calc-bmr")).ToHaveTextAsync("1,502 kcal");
        await Expect(Page.Locator("#test-calc-maintenance")).ToHaveTextAsync("1,802 kcal");
        await Expect(Page.Locator("#test-calc-kcal")).ToHaveTextAsync("1,502 kcal");
        await Expect(Page.Locator("#test-calc-protein")).ToHaveTextAsync("105 g");
        await Expect(Page.Locator("#test-calc-carbs")).ToHaveTextAsync("176 g");
        await Expect(Page.Locator("#test-calc-fat")).ToHaveTextAsync("42 g");
        await Expect(Page.Locator("#test-calc-loss")).ToHaveTextAsync("0.31 kg/week");
        await Expect(Page.Locator("#test-macro-protein")).ToHaveAttributeAsync("title", "protein: 420 kcal (28 %)");

        // Verify that the BMI gauge uses the example measurements and disappears when disabled.
        var includeBmi = testForm.GetByRole(AriaRole.Checkbox, new()
        {
            Name = "Include BMI"
        });
        await includeBmi.CheckAsync();
        var bmi = Page.Locator("#test-calculator-bmi");
        await Expect(bmi.GetByText("27.68", new()
        {
            Exact = true
        })).ToBeVisibleAsync();

        await Expect(bmi.GetByText("Overweight", new()
        {
            Exact = true
        })).ToBeVisibleAsync();
        await includeBmi.UncheckAsync();
        await Expect(bmi).ToBeHiddenAsync();
    }

    /// <summary>
    /// Verifies that invalid example inputs clear the results and that restoring the input recalculates them.
    /// </summary>
    /// <param name="fieldName">The accessible name of the text field to change.</param>
    /// <param name="invalidValue">An input that must invalidate the calculation.</param>
    /// <param name="exampleValue">The original example input that restores the results.</param>
    /// <returns>A task that completes after the invalid and restored states have been verified.</returns>
    [TestCase("Current weight (kg)", "", "100")]
    [TestCase("Current weight (kg)", "501", "100")]
    [TestCase("Target weight (kg)", "19", "85")]
    [TestCase("Target weight (kg)", "500", "85")]
    [TestCase("Height (cm)", "abc", "180")]
    [TestCase("Height (cm)", "99", "180")]
    [TestCase("Age (years)", "30.5", "30")]
    [TestCase("Training sessions per week", "8", "3")]
    [TestCase("Protein per kg of target weight (g)", "0.7", "1.6")]
    [TestCase("Calories from fat (%)", "46", "30")]
    [TestCase("Current weight (kg)", "19", "100")]
    public async Task InvalidExampleInputClearsResultsUntilCorrected(string fieldName, string invalidValue,
        string exampleValue)
    {
        await OpenCalculatorFromDashboardAsync();
        await PlaywrightMethodsHelper.ClickButtonAsync(Page, "Calculation test");

        // Change one field at a time so the error and recovery can be attributed to that input.
        await PlaywrightMethodsHelper.WriteDialogAsync(Page, fieldName, invalidValue);
        await Expect(Page.Locator("#test-calc-explanation")).ToHaveTextAsync("Check your entries.");
        await Expect(Page.Locator("#test-calc-kcal")).ToHaveTextAsync("–");
        await Expect(Page.Locator("#test-macro-protein")).Not.ToHaveAttributeAsync("title", new Regex(".+"));

        // Fix the field and check that the result and macro breakdown are calculated again.
        await PlaywrightMethodsHelper.WriteDialogAsync(Page, fieldName, exampleValue);
        await Expect(Page.Locator("#test-calc-kcal")).ToHaveTextAsync("2,673 kcal");
        await Expect(Page.Locator("#test-macro-protein")).ToHaveAttributeAsync("title", "protein: 544 kcal (20 %)");
    }

    /// <summary>
    /// Verifies the calorie target and weekly weight change for representative numeric deficits.
    /// </summary>
    /// <param name="deficit">The daily deficit entered in the example calculator.</param>
    /// <param name="target">The expected daily calorie target for that deficit.</param>
    /// <param name="weeklyLoss">The expected weekly weight loss displayed for that deficit.</param>
    /// <returns>A task that completes after the entered deficit results have been verified.</returns>
    [TestCase("0", "2,673 kcal", "0.00 kg/week")]
    [TestCase("300", "2,373 kcal", "0.29 kg/week")]
    [TestCase("500", "2,173 kcal", "0.49 kg/week")]
    [TestCase("700", "1,973 kcal", "0.68 kg/week")]
    public async Task CalculationTestAppliesEachDeficit(string deficit, string target, string weeklyLoss)
    {
        await OpenCalculatorFromDashboardAsync();
        await PlaywrightMethodsHelper.ClickButtonAsync(Page, "Calculation test");

        // Hold body fat constant so every case can show its weekly weight change.
        var testForm = Page.Locator("#test-calculator-form");
        await testForm.GetByRole(AriaRole.Spinbutton, new() { Name = "Body fat (%)" }).FillAsync("25");
        await testForm.GetByRole(AriaRole.Spinbutton, new() { Name = "Daily calorie deficit (kcal)" })
            .FillAsync(deficit);
        await Expect(Page.Locator("#test-calc-maintenance")).ToHaveTextAsync("2,673 kcal");
        await Expect(Page.Locator("#test-calc-kcal")).ToHaveTextAsync(target);
        await Expect(Page.Locator("#test-calc-loss")).ToHaveTextAsync(weeklyLoss);
    }

    /// <summary>
    /// Checks that a deficit can produce the minimum target but cannot take it below 1,200 kcal.
    /// </summary>
    /// <returns>A task that completes after checking both sides of the target boundary.</returns>
    [Test]
    public async Task CalculationTestDeficitRejectsTargetsBelowMinimum()
    {
        await OpenCalculatorFromDashboardAsync();
        await PlaywrightMethodsHelper.ClickButtonAsync(Page, "Calculation test");
        var deficit = Page.Locator("#test-calculator-form")
            .GetByRole(AriaRole.Spinbutton, new() { Name = "Daily calorie deficit (kcal)" });

        await deficit.FillAsync("1473");
        await Expect(Page.Locator("#test-calc-kcal")).ToHaveTextAsync("1,200 kcal");
        await deficit.FillAsync("1474");
        await Expect(Page.Locator("#test-calc-kcal")).ToHaveTextAsync("–");
        await Expect(Page.Locator("#test-calc-explanation")).ToHaveTextAsync("Check your entries.");
    }

    /// <summary>
    /// Verifies that example edits stay in the test form and never send a request to change stored data.
    /// </summary>
    /// <returns>A task that completes after the browser requests, regular calculator and saved state are verified.</returns>
    [Test]
    public async Task CalculationTestLeavesRegularCalculatorAndStoredDataUnchanged()
    {
        await OpenCalculatorFromDashboardAsync();
        var savedWeight = Page.Locator("#calculator-form")
            .GetByRole(AriaRole.Textbox, new()
            {
                Name = "Current weight (kg)"
            });
        var originalWeight = await savedWeight.InputValueAsync();
        var originalState = await ReadSavedStateAsync();
        var attemptedWrites = new ConcurrentQueue<string>();

        // Dashboard startup has finished. Block and record any write the example form tries to send.
        await Page.RouteAsync("**/*", async route =>
        {
            if (route.Request.Method is "GET" or "HEAD" or "OPTIONS")
            {
                await route.ContinueAsync();
                return;
            }

            attemptedWrites.Enqueue($"{route.Request.Method} {route.Request.Url}");
            await route.AbortAsync();
        });

        // Update an example value and press Enter to check that the example does not submit.
        await MutationChecks.MarkDocumentAsync(Page);
        await PlaywrightMethodsHelper.ClickButtonAsync(Page, "Calculation test");
        await PlaywrightMethodsHelper.WriteDialogAsync(Page, "Current weight (kg)", "90");
        await Expect(Page.Locator("#test-calc-kcal")).ToHaveTextAsync("2,538 kcal");
        var exampleWeight = Page.Locator("#test-calculator-form")
            .GetByRole(AriaRole.Textbox, new()
            {
                Name = "Current weight (kg)"
            });
        await exampleWeight.PressAsync("Enter");
        await Expect(Page.Locator("#calculation-test")).ToBeVisibleAsync();

        // Return to the regular calculator and verify that its current weight is unchanged.
        await PlaywrightMethodsHelper.ClickButtonAsync(Page, "Back to calculator");
        await Expect(Page.Locator("#calculation-test")).ToBeHiddenAsync();
        await Expect(Page.Locator("#calculation-test-toggle")).ToHaveAttributeAsync("aria-expanded", "false");
        await Expect(savedWeight).ToBeVisibleAsync();
        await Expect(savedWeight).ToHaveValueAsync(originalWeight);

        // Reopening the section keeps the edit in this page. Reloading restores the example.
        await PlaywrightMethodsHelper.ClickButtonAsync(Page, "Calculation test");
        await Expect(exampleWeight).ToHaveValueAsync("90");
        await MutationChecks.ExpectOriginalAsync(Page);
        await Page.ReloadAsync();
        await PlaywrightMethodsHelper.ClickButtonAsync(Page, "Calculation test");
        await Expect(exampleWeight).ToHaveValueAsync("100");
        await Expect(Page.Locator("#calc-explanation")).Not.ToBeEmptyAsync();
        var finalState = await ReadSavedStateAsync();
        Assert.That(attemptedWrites, Is.Empty, "Calculation test sent a request that could change data.");
        Assert.That(finalState, Is.EqualTo(originalState), "Calculation test changed persisted application state.");
    }

    /// <summary>
    /// Opens the calculator from the dashboard and waits for both forms to initialize.
    /// </summary>
    /// <returns>A task that completes when the regular and example calculators have rendered.</returns>
    private async Task OpenCalculatorFromDashboardAsync()
    {
        await Page.GotoAsync(_host.BaseUrl);

        // Wait until the dashboard has loaded its saved state before navigating away.
        await Expect(Page.GetByRole(AriaRole.Heading, new()
        {
            Name = "Your daily overview"
        })).ToBeVisibleAsync();
        await Expect(Page.Locator("#home-workouts")).Not.ToBeEmptyAsync();
        await PlaywrightMethodsHelper.ClickLinkAsync(Page, "Adjust my targets");
        await Expect(Page.GetByRole(AriaRole.Heading, new()
            {
                Name = "Calculate your daily targets"
            }))
            .ToBeVisibleAsync();
        await Expect(Page.Locator("#calc-explanation")).Not.ToBeEmptyAsync();
        await Expect(Page.Locator("#test-calc-kcal")).ToHaveTextAsync("2,673 kcal");
    }

    /// <summary>
    /// Reads the application state directly from the isolated test host.
    /// </summary>
    /// <returns>The saved application state as JSON.</returns>
    private async Task<string> ReadSavedStateAsync()
    {
        var response = await Page.Context.APIRequest.GetAsync($"{_host.BaseUrl}/api/momentum-data");
        await Expect(response).ToBeOKAsync();
        return await response.TextAsync();
    }
}
