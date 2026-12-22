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
    /// Creates navigation for the build configuration and schedules cloud replay on launch and resume.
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
        return CreateNavigationWindow(homePage);
    }

    /// <summary>Registers nutrition replay independently of the production update lifecycle.</summary>
    /// <param name="navigation">The application's normal navigation stack.</param>
    /// <returns>The window with launch and foreground synchronization enabled.</returns>
    private Window CreateSyncWindow(NavigationPage navigation)
    {
        var window = new Window(navigation);
        window.Created += (_, _) => StartNutritionSync();
        window.Resumed += (_, _) => StartNutritionSync();
        return window;
    }

    /// <summary>
    /// Defers cloud queue replay until after the window becomes active.
    /// </summary>
    private void StartNutritionSync()
    {
        _ = Task.Run(() => _services.GetService<SupabaseNutritionStore>()?.StartSynchronization());
    }
}
