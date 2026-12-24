using Android.App;
using Android.Content.PM;
using Android.OS;
using AndroidX.Activity;
using AndroidX.Core.View;
using Microsoft.Maui.Platform;
using NativeView = Android.Views.View;
using WindowInsets = Android.Views.WindowInsets;
using MauiApplication = Microsoft.Maui.Controls.Application;

namespace MomentumGroves.Mobile;

/// <summary>
/// Hosts the application on Android.
/// </summary>
[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true,
    WindowSoftInputMode = Android.Views.SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode |
                           ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity, NativeView.IOnApplyWindowInsetsListener
{
    /// <summary>
    /// Applies themed system chrome to match the MAUI navigation bar.
    /// </summary>
    /// <param name="savedInstanceState">The previous activity state, if available.</param>
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            OnBackPressedDispatcher.AddCallback(this, new MauiBackCallback(this));
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(35) && FindViewById(Android.Resource.Id.Content) is { } content)
        {
            content.SetOnApplyWindowInsetsListener(this);
            content.RequestApplyInsets();
        }

        var app = (App)MauiApplication.Current!;
        app.RequestedThemeChanged += ThemeChanged;
        ApplyChrome(app);
    }

    /// <summary>Reserves system and keyboard space once at the activity content boundary.</summary>
    /// <param name="view">The Android content frame hosting the MAUI window.</param>
    /// <param name="insets">Current visible system bars, cutout and keyboard.</param>
    /// <returns>Consumed insets so child controls do not add the same padding again.</returns>
    public WindowInsets OnApplyWindowInsets(NativeView view, WindowInsets insets)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(35))
        {
            return insets;
        }

        var safe = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout() |
                                    WindowInsets.Type.Ime());
        view.SetPadding(safe.Left, safe.Top, safe.Right, safe.Bottom);
        return WindowInsets.Consumed;
    }

    /// <summary>Routes committed Android back gestures through MAUI 8's modal and Shell guards.</summary>
    /// <param name="activity">The host whose dispatcher owns the callback.</param>
    private class MauiBackCallback(MainActivity activity) : OnBackPressedCallback(true)
    {
        /// <summary>Delegates unhandled root navigation to Android without re-entering this callback.</summary>
        public override void HandleOnBackPressed()
        {
            var window =
                MauiApplication.Current?.Windows.FirstOrDefault(item =>
                    ReferenceEquals(item.Handler?.PlatformView, activity));
            if (window is IWindow host && host.BackButtonClicked())
            {
                return;
            }

            Enabled = false;
            try
            {
                activity.OnBackPressedDispatcher.OnBackPressed();
            }
            finally
            {
                Enabled = true;
            }
        }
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
        if (Window is not { } window)
        {
            return;
        }

        var panel = ((Color)app.Resources["PanelColor"]).ToPlatform();
        if (OperatingSystem.IsAndroidVersionAtLeast(35))
        {
            FindViewById(Android.Resource.Id.Content)?.SetBackgroundColor(panel);
            window.NavigationBarContrastEnforced = false;
        }
        else
        {
            window.SetStatusBarColor(panel);
            window.SetNavigationBarColor(panel);
        }

        if (WindowCompat.GetInsetsController(window, window.DecorView) is { } controller)
        {
            var light = app.UserAppTheme == AppTheme.Light;
            controller.AppearanceLightStatusBars = light;
            controller.AppearanceLightNavigationBars = light;
        }
    }
}