using Microsoft.Playwright;
using MomentumGroves.PlaywrightTests.Helper;
using static MomentumGroves.PlaywrightTests.Helper.MutationChecks;

namespace MomentumGroves.PlaywrightTests;

[TestFixture]
public class TrainingTests : IsolatedPageTest
{
    /// <summary>Checks group creation and rename with rollback, then programme, exercise and completion updates.</summary>
    /// <returns>A task completed after removing the programme.</returns>
    [Test]
    public async Task ProgrammeChangesRefreshTabsExercisesAndProgress()
    {
        await OpenTrainingAsync();
        await Page.Locator("#training-add-group").ClickAsync();
        await SaveGroupAsync("Strength");
        await Page.Locator("#training-rename-group").ClickAsync();
        await SaveGroupAsync("Weekly strength");
        await Expect(Page.GetByRole(AriaRole.Tab, new() { Name = "Strength", Exact = true })).ToHaveCountAsync(0);
        await Page.Locator("#training-dashboard-group").ClickAsync();
        await Expect(Page.Locator("#save-message")).ToContainTextAsync("will appear on the dashboard");
        await Expect(Page.Locator("#training-dashboard-group")).ToHaveAttributeAsync("aria-pressed", "true");
        await AddExerciseAsync();
        var title = Page.Locator("[data-title]");
        await title.FillAsync("Monday");
        await title.BlurAsync();
        await ExpectSavedAsync();
        var exercise = Page.Locator("[data-field=name]");
        await exercise.FillAsync("Squat");
        await exercise.BlurAsync();
        await ExpectSavedAsync();
        var kilograms = Page.Locator("[data-field=kg]");
        await kilograms.FillAsync("-3");
        await kilograms.BlurAsync();
        await Expect(Page.Locator("#save-message")).ToContainTextAsync("zero or more kilograms");
        await Expect(kilograms).ToHaveValueAsync("-3");
        await kilograms.FillAsync("35");
        await kilograms.BlurAsync();
        await ExpectSavedAsync();
        var done = Page.Locator("[data-done]");
        await done.CheckAsync();
        await CheckProgressAsync("1");
        await Expect(done).ToBeCheckedAsync();
        await done.UncheckAsync();
        await CheckProgressAsync("0");
        await Expect(done).Not.ToBeCheckedAsync();
        await CheckDashboardWorkoutAsync();
        await Expect(title).ToHaveValueAsync("Monday");
        await Expect(exercise).ToHaveValueAsync("Squat");
        await Page.Locator("[data-remove-exercise]").ClickAsync();
        await ExpectSavedAsync();
        await Expect(exercise).ToHaveCountAsync(0);
        await DeleteAsync(Page.Locator("[data-remove-box]"));
        await ExpectSavedAsync();
        await Expect(Page.Locator("[data-box-id]")).ToHaveCountAsync(0);
        await Expect(Page.Locator("#training-days")).ToContainTextAsync("No programmes yet.");
        await Page.Locator("[data-program=progress]").ClickAsync();
        await Expect(Page.Locator("#training-progress-category option, #training-progress-topic option"))
            .ToHaveCountAsync(0);
        await Expect(Page.Locator("#training-progress-exercise option")).ToHaveCountAsync(1);
        await ExpectOriginalAsync(Page);
    }

    /// <summary>Checks completion and reversal through the separate dashboard controls after programme edits.</summary>
    /// <returns>A task completed when the dashboard reflects both confirmed changes.</returns>
    private async Task CheckDashboardWorkoutAsync()
    {
        var dashboard = await Page.Context.NewPageAsync();
        try
        {
            await dashboard.GotoAsync(BaseUrl);
            var workout = dashboard.GetByRole(AriaRole.Checkbox, new() { Name = "Monday completed" });
            await Expect(workout).ToBeVisibleAsync();
            await Expect(workout).Not.ToBeCheckedAsync();
            await MarkDocumentAsync(dashboard);
            foreach (var completed in new[] { true, false })
            {
                var response = await dashboard.RunAndWaitForResponseAsync(() => workout.SetCheckedAsync(completed),
                    result => result.Request.Method == "PUT" && result.Url == BaseUrl + "/api/training/completion");
                Assert.That(response.Ok, Is.True);
                await Expect(workout).ToBeEnabledAsync();
                await Expect(workout).ToHaveJSPropertyAsync("checked", completed);
                await ExpectOriginalAsync(dashboard);
            }
        }
        finally
        {
            await dashboard.CloseAsync();
        }
    }

    /// <summary>Prepares one saved exercise and opens its picture editor.</summary>
    /// <returns>The visible exercise picture dialog.</returns>
    private async Task<ILocator> OpenImageEditorAsync()
    {
        await OpenTrainingAsync();
        await Page.Locator("#training-add-group").ClickAsync();
        var group = Page.Locator("#training-group-dialog");
        await group.Locator("input").FillAsync("Images");
        await SubmitAsync(group, group.Locator("[type=submit]"));
        await AddExerciseAsync();
        var description = Page.Locator("[data-field=description]");
        await description.FillAsync("Keep the knees aligned");
        await description.BlurAsync();
        await ExpectSavedAsync();
        await Page.Locator("[data-image-picker]").ClickAsync();
        var dialog = Page.Locator("#training-image-dialog");
        await Expect(dialog).ToBeVisibleAsync();
        return dialog;
    }

    /// <summary>Creates a one-pixel PNG payload without reading any personal files.</summary>
    /// <returns>A valid upload for the picture editor.</returns>
    private static FilePayload SampleImage()
    {
        return new FilePayload
        {
            Name = "sample.png",
            MimeType = "image/png",
            Buffer = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=")
        };
    }

    /// <summary>Checks draft retention and retry during both stages of saving a picture.</summary>
    /// <param name="endpoint">The stage that should reject its first request.</param>
    /// <param name="message">Expected stage-specific feedback.</param>
    /// <param name="uploads">Expected upload attempts including retries.</param>
    /// <returns>A task completed after retrying without selecting a file again.</returns>
    [TestCase("training-images", "Storage is unavailable", 2)]
    [TestCase("training/programmes", "Could not save the exercise picture", 1)]
    public async Task FailedUploadRetainsSelectedPicture(string endpoint, string message, int uploads)
    {
        var dialog = await OpenImageEditorAsync();
        var attempts = 0;
        Page.Request += (_, request) =>
        {
            if (request.Method == "POST" && request.Url == BaseUrl + "/api/training-images")
            {
                Interlocked.Increment(ref attempts);
            }
        };
        await Page.RouteAsync("**/api/" + endpoint, route => route.FulfillAsync(new() { Status = 503 }),
            new() { Times = 1 });
        var file = dialog.Locator("#training-image-file");
        await file.SetInputFilesAsync(SampleImage());
        await Expect(dialog.Locator("[data-image-status]")).ToContainTextAsync(message);
        await Expect(dialog).ToBeVisibleAsync();
        await Expect(dialog.Locator("[data-upload-image]")).ToBeEnabledAsync();
        await Expect(file).ToHaveValueAsync(new Regex("sample[.]png$"));
        var description = Page.Locator("[data-field=description]");
        await Expect(description).ToHaveValueAsync("Keep the knees aligned");
        await Expect(Page.Locator(".training-exercise-media img")).ToHaveCountAsync(0);
        await SubmitAsync(dialog, dialog.Locator("[data-retry-image]"));
        await Expect(file).ToHaveValueAsync("");
        await Expect(description).ToHaveValueAsync("Keep the knees aligned");
        await Expect(Page.Locator(".training-exercise-media img"))
            .ToHaveAttributeAsync("src", new Regex("sample[.]png$"));
        Assert.That(attempts, Is.EqualTo(uploads));
    }

    /// <summary>Verifies invalid image handling, upload, removal and reuse through the gallery.</summary>
    /// <returns>A task completed after reapplying the uploaded image from the gallery.</returns>
    [Test]
    public async Task ExerciseImageRefreshesAfterUploadAndGallerySelection()
    {
        var dialog = await OpenImageEditorAsync();
        var picker = Page.Locator("[data-image-picker]");
        var file = dialog.Locator("#training-image-file");
        await file.SetInputFilesAsync(new FilePayload
            { Name = "invalid.png", MimeType = "image/png", Buffer = [1, 2, 3] });
        await Expect(dialog.Locator("[data-image-status]")).ToContainTextAsync("Choose a JPG");
        await Expect(file).ToHaveValueAsync(new Regex("invalid[.]png$"));
        await Expect(dialog.Locator("[data-retry-image]")).ToBeHiddenAsync();
        await Expect(dialog).ToBeVisibleAsync();
        await Expect(Page.Locator("[data-field=name]")).ToHaveValueAsync("New exercise");
        await Expect(Page.Locator(".training-exercise-media img")).ToHaveCountAsync(0);
        await Expect(dialog.Locator("[data-upload-image]")).ToBeEnabledAsync();
        await file.SetInputFilesAsync(SampleImage());
        await ExpectClosedAsync(dialog);
        await Expect(file).ToHaveValueAsync("");
        var image = Page.Locator(".training-exercise-media img");
        await Expect(image).ToHaveAttributeAsync("src", new Regex("^/TrainingImages/.+sample[.]png$"));
        var source = await image.GetAttributeAsync("src");
        await Page.Locator("[data-image-remove]").ClickAsync();
        await ExpectSavedAsync();
        await Expect(image).ToHaveCountAsync(0);
        await picker.ClickAsync();
        await dialog.Locator("[data-pick-image]").ClickAsync();
        var sample = dialog.Locator("[data-image-gallery] button").Filter(new() { HasText = "sample" });
        await Page.RouteAsync("**/api/training/programmes", route => route.FulfillAsync(new() { Status = 400 }),
            new() { Times = 1 });
        await sample.ClickAsync();
        await Expect(dialog.Locator("[data-image-status]")).ToContainTextAsync("Could not save the exercise picture");
        await Expect(dialog).ToBeVisibleAsync();
        await Expect(sample).ToBeVisibleAsync();
        await Expect(image).ToHaveCountAsync(0);
        await SubmitAsync(dialog, sample);
        await Expect(image).ToHaveAttributeAsync("src", source!);
        await ExpectOriginalAsync(Page);
    }

    /// <summary>Waits for the training tabs and their event handlers.</summary>
    /// <returns>A task completed when the initial tabs are present.</returns>
    private async Task OpenTrainingAsync()
    {
        await Page.GotoAsync(BaseUrl + "/Training");
        await Expect(Page.Locator("[data-program=progress]")).ToBeVisibleAsync();
        await MarkDocumentAsync(Page);
    }

    /// <summary>Rejects the first submission and verifies the selected tab after a real retry.</summary>
    /// <param name="value">The new group name.</param>
    /// <returns>A task completed once the saved group is selected.</returns>
    private async Task SaveGroupAsync(string value)
    {
        var dialog = Page.Locator("#training-group-dialog");
        var name = dialog.Locator("[name=groupName]");
        var submit = dialog.Locator("[type=submit]");
        await name.FillAsync("   ");
        await submit.ClickAsync();
        await Expect(dialog).ToBeVisibleAsync();
        await Expect(name).ToHaveJSPropertyAsync("validationMessage", "Enter a group name.");
        await name.FillAsync(value);
        await RejectAsync(dialog, submit, "**/api/training/programmes", dialog.Locator("output"), name, value);
        await Expect(Page.Locator("#training-program-tabs")).Not.ToContainTextAsync(value);
        await SubmitAsync(dialog, submit);
        await Expect(Page.Locator("[data-program][aria-selected=true]")).ToHaveTextAsync(value);
    }

    /// <summary>Adds one programme and one exercise to a newly selected empty group.</summary>
    /// <returns>A task completed when the new exercise is saved.</returns>
    private async Task AddExerciseAsync()
    {
        await Page.Locator("#training-add-box").ClickAsync();
        await ExpectSavedAsync();
        await Expect(Page.Locator("[data-title]")).ToHaveValueAsync("New programme");
        await Page.Locator("[data-add-exercise]").ClickAsync();
        await ExpectSavedAsync();
        await Expect(Page.Locator("[data-field=name]")).ToHaveValueAsync("New exercise");
    }

    /// <summary>Waits for the asynchronous programme write to finish.</summary>
    /// <returns>A task completed after the saving indicator changes to success.</returns>
    private async Task ExpectSavedAsync()
    {
        await Expect(Page.Locator("#save-message")).ToContainTextAsync("Training programmes saved.");
    }

    /// <summary>Checks completion statistics after the save finishes and restores the programme tab.</summary>
    /// <param name="count">Expected day and workout count for the single programme.</param>
    /// <returns>A task completed when the programme is visible again.</returns>
    private async Task CheckProgressAsync(string count)
    {
        await Expect(Page.Locator("[data-done]")).ToBeEnabledAsync();
        await Expect(Page.Locator("#training-progress-weeks .training-chart-column strong").Last)
            .ToHaveTextAsync(count);
        await Expect(Page.Locator("#training-progress-stats strong")).ToHaveTextAsync(new[] { count, count, count });
        await Page.Locator("[data-program=progress]").ClickAsync();
        await Expect(Page.Locator("#training-progress-category option:checked")).ToHaveTextAsync("Weekly strength");
        await Expect(Page.Locator("#training-progress-topic option:checked")).ToHaveTextAsync("Monday");
        await Page.Locator("#training-progress-exercise").SelectOptionAsync(new SelectOptionValue { Label = "Squat" });
        var history = Page.Locator("#training-progress-strength");
        await Expect(history).ToContainTextAsync(count == "1" ? "1 entries · latest 35 kg" : "No training history");
        await Expect(history.Locator(".training-line-chart")).ToHaveCountAsync(count == "1" ? 1 : 0);
        await Page.GetByRole(AriaRole.Tab, new() { Name = "Weekly strength" }).ClickAsync();
    }
}
