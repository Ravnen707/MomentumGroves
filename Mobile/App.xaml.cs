using MomentumGroves.Mobile.Views.Nutrition;
using MomentumGroves.Mobile.Service.Supabase;
using MomentumGroves.Mobile.Views;
namespace MomentumGroves.Mobile;

/// <summary>
/// Provides the Android application's entry point.
/// </summary>
public partial class App : Application
{
    private readonly HomePage _homePage;
    private readonly IServiceProvider _services;

    /// <summary>
    /// Initializes the application.
    /// </summary>
    /// <param name="homePage">The app home page.</param>
    /// <param name="services">The app services used for deferred cloud synchronization.</param>
    public App(HomePage homePage, IServiceProvider services)
    {
        InitializeComponent();
        _homePage = homePage;
        _services = services;
    }

    /// <summary>
    /// Creates the navigation window and schedules pending cloud replay after launch.
    /// </summary>
    /// <param name="activationState">The platform activation state.</param>
    /// <returns>The application window.</returns>
    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(NutritionLayout.Navigation(_homePage));
        window.Created += (_, _) => StartNutritionSync();
        window.Resumed += (_, _) => StartNutritionSync();
        var updates = _services.GetRequiredService<ViewModels.UpdateViewModel>();
        window.Resumed += (_, _) => updates.Resume();
        window.Activated += async (_, _) =>
        {
            if (!_updatesStarted)
            {
                _updatesStarted = true;
                if (updates.Start() is { } notice)
                {
                    await _homePage.DisplayAlert("Application Updates", notice, "OK");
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
