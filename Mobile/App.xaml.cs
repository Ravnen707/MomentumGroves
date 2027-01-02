using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.Views.Nutrition;
using MomentumGroves.Mobile.Service.Supabase;
using MomentumGroves.Mobile.Views;

namespace MomentumGroves.Mobile;

/// <summary>
/// Provides the Android application's entry point.
/// </summary>
public partial class App : Application
{
    public const string LightPreference = "Appearance.Light";
    private readonly IServiceProvider _services;
    private string _dayAccent = NutritionLayout.Normal;

    /// <summary>
    /// Initializes the application.
    /// </summary>
    /// <param name="services">Services for cloud synchronization and mandatory updates.</param>
    public App(IServiceProvider services)
    {
        InitializeComponent();
        _services = services;
        SelectTheme(Preferences.Default.Get(LightPreference, false));
    }

    /// <summary>Applies an explicit app theme independently of Android's system preference.</summary>
    /// <param name="light">Whether the user selected light mode.</param>
    public void SelectTheme(bool light)
    {
        NutritionLayout.ApplyTheme(Resources, light, _dayAccent);
        UserAppTheme = light ? AppTheme.Light : AppTheme.Dark;
    }

    /// <summary>Updates the session's visual resources for the confirmed diary selection.</summary>
    /// <param name="sick">Whether the selected day is sick.</param>
    /// <param name="cheat">Whether the selected day is a cheat day.</param>
    /// <param name="date">Local day shown by the diary.</param>
    public void SelectDay(DateOnly date, bool sick, bool cheat)
    {
        var accent = NutritionLayout.DayAccent(date, sick, cheat);
        if (_dayAccent == accent)
        {
            return;
        }

        _dayAccent = accent;
        NutritionLayout.ApplyDay(Resources, UserAppTheme == AppTheme.Light, accent);
    }

    /// <summary>
    /// Creates navigation for the build configuration and schedules cloud replay on launch and resume.
    /// </summary>
    /// <param name="activationState">The platform activation state.</param>
    /// <returns>The application window.</returns>
    protected override Window CreateWindow(IActivationState? activationState)
    {
        var homePage = _services.GetRequiredService<HomePage>();
        return CreateNavigationWindow(homePage);
    }

    /// <summary>Attaches foreground achievement tracking and nutrition replay to the application window.</summary>
    /// <param name="navigation">The shell retaining the application's section stacks.</param>
    /// <returns>The window with launch and foreground synchronization enabled.</returns>
    private Window CreateSyncWindow(HomePage navigation)
    {
        var window = new Window(navigation);
        _ = new AchievementNotifications(window, _services.GetRequiredService<AchievementMonitor>());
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
