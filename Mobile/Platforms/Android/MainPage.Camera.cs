using Android.Content.PM;

namespace MomentumGroves.Mobile.Views;

public partial class MainPage
{
    /// <summary>Checks for camera hardware before requesting scanner access.</summary>
    /// <returns>Whether Android reports an available camera feature.</returns>
    private static bool HasCamera()
    {
        return Android.App.Application.Context.PackageManager?.HasSystemFeature(PackageManager.FeatureCameraAny) ==
               true;
    }
}