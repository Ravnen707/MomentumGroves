using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace MomentumGroves.PlaywrightTests.Helper;

public static class MutationChecks
{
    /// <summary>Marks this document so even a same-URL reload invalidates the subsequent check.</summary>
    /// <param name="page">The page about to change.</param>
    /// <returns>A task completed when the marker is installed.</returns>
    public static async Task MarkDocumentAsync(IPage page)
    {
        await page.EvaluateAsync("""
                                 () => {
                                     const root = document.documentElement;
                                     root.dataset.playwrightOriginal = location.href;
                                     const invalidate = () => delete root.dataset.playwrightOriginal;
                                     for (const event of ['pagehide', 'popstate', 'hashchange']) {
                                         window.addEventListener(event, invalidate, {once: true});
                                     }
                                     window.navigation?.addEventListener('navigate', invalidate, {once: true});
                                 }
                                 """);
    }

    /// <summary>Checks that the browser updated the original document.</summary>
    /// <param name="page">The page after rendering the new state.</param>
    /// <returns>A task completed after checking the marker.</returns>
    public static async Task ExpectOriginalAsync(IPage page)
    {
        await Expect(page.Locator("html")).ToHaveAttributeAsync("data-playwright-original", page.Url);
    }

    /// <summary>Checks automatic closure without dismissing a stuck dialog.</summary>
    /// <param name="dialog">The native dialog being submitted.</param>
    /// <param name="button">The action that should close it.</param>
    /// <returns>A task that fails if the dialog remains open after five seconds.</returns>
    public static async Task SubmitAsync(ILocator dialog, ILocator button)
    {
        await Expect(dialog).ToBeVisibleAsync();
        await button.ClickAsync();
        await ExpectClosedAsync(dialog);
    }

    /// <summary>Verifies automatic closure after a submission or file selection in the original document.</summary>
    /// <param name="dialog">The editor expected to close.</param>
    /// <returns>A task completed when the dialog is closed and hidden.</returns>
    public static async Task ExpectClosedAsync(ILocator dialog)
    {
        await Expect(dialog).ToHaveJSPropertyAsync("open", false, new() { Timeout = 5000 });
        await Expect(dialog).ToBeHiddenAsync();
        await ExpectOriginalAsync(dialog.Page);
    }

    /// <summary>Rejects one write and checks that the dialog returns to an editable state with its draft intact.</summary>
    /// <param name="dialog">The open editor.</param>
    /// <param name="button">The submit control.</param>
    /// <param name="endpoint">The write URL pattern.</param>
    /// <param name="error">The editor's failure message.</param>
    /// <param name="field">The draft field to check.</param>
    /// <param name="value">The value entered before submitting.</param>
    /// <returns>A task completed after the rejected save has been handled.</returns>
    public static async Task RejectAsync(ILocator dialog, ILocator button, string endpoint, ILocator error,
        ILocator field, string value)
    {
        await dialog.Page.RouteAsync(endpoint, route => route.FulfillAsync(new()
        {
            Status = 400,
            ContentType = "application/json",
            Body = """{"message":"Rejected draft"}"""
        }), new() { Times = 1 });
        await button.ClickAsync();
        var expected = endpoint.EndsWith("/training/programmes", StringComparison.Ordinal)
            ? "Could not save the programme group"
            : "Rejected draft";
        await Expect(error).ToContainTextAsync(expected);
        await Expect(error).ToBeVisibleAsync();
        await Expect(dialog).ToBeVisibleAsync();
        await Expect(button).ToBeEnabledAsync();
        await Expect(field).ToHaveValueAsync(value);
        await ExpectOriginalAsync(dialog.Page);
    }

    /// <summary>Accepts the confirmation for a single deletion.</summary>
    /// <param name="button">The delete button on the test record.</param>
    /// <returns>A task completed after accepting the confirmation.</returns>
    public static async Task DeleteAsync(ILocator button)
    {
        var confirmation = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler<IDialog> accept = async (_, dialog) =>
        {
            try
            {
                await dialog.AcceptAsync();
                confirmation.TrySetResult(dialog.Type);
            }
            catch (Exception error)
            {
                confirmation.TrySetException(error);
            }
        };
        button.Page.Dialog += accept;
        try
        {
            await button.ClickAsync();
            Assert.That(await confirmation.Task.WaitAsync(TimeSpan.FromSeconds(5)), Is.EqualTo("confirm"));
        }
        finally
        {
            button.Page.Dialog -= accept;
        }
    }

    /// <summary>Enters a complete nutrition profile.</summary>
    /// <param name="form">The manual food or ingredient form.</param>
    /// <param name="name">The food name.</param>
    /// <returns>A task completed when the draft contains all nutrients.</returns>
    public static async Task FillFoodAsync(ILocator form, string name)
    {
        await form.Locator("[name=name]").FillAsync(name);
        await form.Locator("[name=kcal]").FillAsync("100");
        await form.Locator("[name=protein]").FillAsync("5");
        await form.Locator("[name=carbs]").FillAsync("20");
        await form.Locator("[name=fat]").FillAsync("0");
        await form.Locator("[name=fiber]").FillAsync("2");
    }
}