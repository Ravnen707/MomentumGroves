using MomentumGroves.Mobile.Views.Nutrition;

namespace MomentumGroves.Mobile.Views;

public class UpdatesPage : ContentPage
{
    /// <summary>Explains the development build policy without exposing production update actions.</summary>
    public UpdatesPage()
    {
        Title = "Application Updates";
        BackgroundColor = NutritionLayout.Canvas;
        Content = new ScrollView
        {
            Padding = 24,
            Content = NutritionLayout.Section("Development build",
                NutritionControls.Text("Production updates are disabled in development builds. This app won’t check for, download or install production updates."),
                NutritionControls.Text($"Installed   {AppInfo.VersionString} ({AppInfo.BuildString})", true))
        };
    }
}
