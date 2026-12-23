namespace MomentumGroves.Mobile.Views.Nutrition;

/// <summary>Hosts the dated log while keeping diary mutations attached to their initiating page.</summary>
public class ConsumptionLogPage : ContentPage
{
    /// <summary>Activates the shared diary when the log becomes visible.</summary>
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (Content is NutritionView log)
        {
            await log.ActivateAsync();
        }
    }

    /// <summary>Stops diary reads and queue notifications when leaving the log.</summary>
    protected override void OnDisappearing()
    {
        if (Content is NutritionView log)
        {
            log.Deactivate();
        }
        base.OnDisappearing();
    }

    /// <summary>Prevents hardware back navigation during deletion or a child page transition.</summary>
    /// <returns>Whether the page consumed the back action.</returns>
    protected override bool OnBackButtonPressed()
    {
        return Content is NutritionView { Busy: true } || base.OnBackButtonPressed();
    }
}
