using Android.App;
using Android.Runtime;
using AndroidX.AppCompat.App;
using Microsoft.Maui;

namespace MomentumGroves.Mobile;

/// <summary>
/// Initializes the Android host.
/// </summary>
[Application]
public class MainApplication : MauiApplication
{
    /// <summary>
    /// Initializes the Android host.
    /// </summary>
    public MainApplication(IntPtr handle, JniHandleOwnership ownership) : base(handle, ownership)
    {
    }

    /// <summary>Shares the native dialog and system palette with MAUI before any page is created.</summary>
    /// <param name="resources">The application's resource dictionary.</param>
    /// <param name="light">Whether the user selected light mode.</param>
    public static void ApplyPalette(ResourceDictionary resources, bool light)
    {
        AppCompatDelegate.DefaultNightMode = light ? AppCompatDelegate.ModeNightNo : AppCompatDelegate.ModeNightYes;
        resources["BrandColor"] =
            ReadColor(light ? Resource.Color.groves_light_accent : Resource.Color.groves_dark_accent);
        resources["CanvasColor"] =
            ReadColor(light ? Resource.Color.groves_light_canvas : Resource.Color.groves_dark_canvas);
        resources["PanelColor"] =
            ReadColor(light ? Resource.Color.groves_light_panel : Resource.Color.groves_dark_panel);
        resources["InkColor"] = ReadColor(light ? Resource.Color.groves_light_text : Resource.Color.groves_dark_text);
    }

    /// <summary>Reads an opaque palette entry independent of the current Android night configuration.</summary>
    /// <param name="id">The explicitly themed Android colour resource.</param>
    /// <returns>The equivalent MAUI colour.</returns>
    private static Color ReadColor(int id)
    {
        var native =
            new Android.Graphics.Color(
                AndroidX.Core.Content.ContextCompat.GetColor(Android.App.Application.Context, id));
        return Color.FromRgb(native.R, native.G, native.B);
    }

    /// <summary>
    /// Creates the MAUI application.
    /// </summary>
    /// <returns>The application.</returns>
    protected override MauiApp CreateMauiApp()
    {
        return MauiProgram.CreateMauiApp();
    }
}