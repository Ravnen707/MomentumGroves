using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views;

internal sealed class SettingsMenuPage : ContentPage
{
    private bool _opening;

    /// <summary>
    /// Groups account and PC connection settings under one home destination.
    /// </summary>
    /// <param name="services">The app services used to open settings on demand.</param>
    public SettingsMenuPage(IServiceProvider services)
    {
        Title = "Settings";
        BackgroundColor = Color.FromArgb("#101417");
        Content = new VerticalStackLayout
        {
            Padding = 24, Spacing = 14,
            Children =
            {
                Action("Settings", () => OpenAsync(services.GetRequiredService<DataSettingsPage>)),
                Action("PC Settings", () => OpenAsync(services.GetRequiredService<PcSyncPage>)),
                Action("Application Updates", () => OpenAsync(services.GetRequiredService<UpdatesPage>))
            }
        };
    }

    /// <summary>
    /// Opens the selected settings screen without stacking duplicate pages.
    /// </summary>
    /// <param name="resolve">The destination factory.</param>
    /// <returns>The navigation task.</returns>
    private async Task OpenAsync(Func<Page> resolve)
    {
        if (_opening)
        {
            return;
        }

        _opening = true;
        try
        {
            await Navigation.PushAsync(resolve());
        }
        finally
        {
            _opening = false;
        }
    }
}
