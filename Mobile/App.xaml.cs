using MomentumGroves.Mobile.Views.Nutrition;
using MomentumGroves.Mobile.Service.Supabase;
using MomentumGroves.Mobile.Views;
namespace MomentumGroves.Mobile;

/// <summary>
/// Provides the Android application's entry point.
/// </summary>
public partial class App : Application
{
    private readonly IServiceProvider _services;

    /// <summary>
    /// Initializes the application.
    /// </summary>
    /// <param name="services">Services for cloud synchronization and mandatory updates.</param>
    public App(IServiceProvider services)
    {
        InitializeComponent();
        _services = services;
    }

    /// <summary>
    /// Restricts navigation to required updates and schedules cloud replay and GitHub checks on launch and resume.
    /// </summary>
    /// <param name="activationState">The platform activation state.</param>
    /// <returns>The application window.</returns>
    protected override Window CreateWindow(IActivationState? activationState)
    {
        Resources["CanvasColor"] = NutritionLayout.Canvas;
        Resources["PanelColor"] = NutritionLayout.Panel;
        Resources["InkColor"] = NutritionLayout.Ink;
        Resources["MutedColor"] = NutritionLayout.Muted;
        Resources["AccentColor"] = NutritionLayout.Accent;
        Resources["LineBrush"] = new SolidColorBrush(NutritionLayout.Line);
        var homePage = _services.GetRequiredService<HomePage>();
        var updates = _services.GetRequiredService<ViewModels.UpdateViewModel>();
        var navigation = NutritionLayout.Navigation(homePage);
        var window = new Window(navigation);
        Action enforceUpdate = () =>
        {
            if (updates.Required && window.Page == navigation)
            {
                window.Page = NutritionLayout.Navigation(_services.GetRequiredService<UpdatesPage>());
            }
            else if (!updates.Required && window.Page != navigation)
            {
                window.Page = navigation;
            }
        };
        enforceUpdate();
        updates.Changed += enforceUpdate;
        window.Destroying += (_, _) => updates.Changed -= enforceUpdate;
        window.Created += (_, _) => StartNutritionSync();
        window.Resumed += (_, _) => StartNutritionSync();
        window.Resumed += (_, _) =>
        {
            updates.Resume();
            _ = updates.CheckAutomaticallyAsync();
        };
        window.Activated += async (_, _) =>
        {
            if (!_updatesStarted)
            {
                _updatesStarted = true;
                var notice = updates.Start();
                _ = updates.CheckAutomaticallyAsync();
                if (notice != null)
                {
                    await homePage.DisplayAlert("Application Updates", notice, "OK");
                }
            }
        };
        return window;
    }

    private bool _updatesStarted;

    /// <summary>
    /// Defers cloud queue replay until after the window becomes active.
    /// </summary>
    private void StartNutritionSync()
    {
        _ = Task.Run(() => _services.GetService<SupabaseNutritionStore>()?.StartSynchronization());
    }
}
