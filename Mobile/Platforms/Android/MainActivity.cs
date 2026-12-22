using Android.App;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.View;
using Microsoft.Maui;
using Microsoft.Maui.Platform;
using MomentumGroves.Mobile.Views.Nutrition;

namespace MomentumGroves.Mobile;

/// <summary>
/// Hosts the application on Android.
/// </summary>
[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, WindowSoftInputMode = Android.Views.SoftInput.AdjustResize,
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
        if (Window is { } window)
        {
            // The app still targets API 34, where the system continues to honor the status bar color.
#pragma warning disable CA1422
            window.SetStatusBarColor(NutritionLayout.Header.ToPlatform());
            window.SetNavigationBarColor(NutritionLayout.Panel.ToPlatform());
#pragma warning restore CA1422
            if (WindowCompat.GetInsetsController(window, window.DecorView) is { } controller)
            {
                controller.AppearanceLightStatusBars = NutritionLayout.Light;
                controller.AppearanceLightNavigationBars = NutritionLayout.Light;
            }
        }
    }
}
