using Android.App;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.View;
using Microsoft.Maui;
using Microsoft.Maui.Platform;
using MauiApplication = Microsoft.Maui.Controls.Application;

namespace MomentumGroves.Mobile;

/// <summary>
/// Hosts the application on Android.
/// </summary>
[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true,
    WindowSoftInputMode = Android.Views.SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode |
                           ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    /// <summary>
    /// Applies themed system chrome to match the MAUI navigation bar.
    /// </summary>
    /// <param name="savedInstanceState">The previous activity state, if available.</param>
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var app = (App)MauiApplication.Current!;
        app.RequestedThemeChanged += ThemeChanged;
        ApplyChrome(app);
    }

    /// <summary>Releases the activity's theme subscription.</summary>
    protected override void OnDestroy()
    {
        if (MauiApplication.Current is App app)
        {
            app.RequestedThemeChanged -= ThemeChanged;
        }

        base.OnDestroy();
    }

    /// <summary>Refreshes system bars when the application theme changes.</summary>
    /// <param name="sender">The MAUI application.</param>
    /// <param name="args">The requested appearance.</param>
    private void ThemeChanged(object? sender, AppThemeChangedEventArgs args)
    {
        var app = (App)MauiApplication.Current!;
        ApplyChrome(app);
    }

    /// <summary>Uses the shared panel colour and contrasting system icons.</summary>
    /// <param name="app">The current application.</param>
    private void ApplyChrome(App app)
    {
        var panel = ((Microsoft.Maui.Graphics.Color)app.Resources["PanelColor"]).ToPlatform();
        var light = app.UserAppTheme == AppTheme.Light;
        if (Window is { } window)
        {
#pragma warning disable CA1422
            window.SetStatusBarColor(panel);
            window.SetNavigationBarColor(panel);
#pragma warning restore CA1422
            if (WindowCompat.GetInsetsController(window, window.DecorView) is { } controller)
            {
                controller.AppearanceLightStatusBars = light;
                controller.AppearanceLightNavigationBars = light;
            }
        }
    }
}