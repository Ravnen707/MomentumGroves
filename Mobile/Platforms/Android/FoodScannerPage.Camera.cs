using AndroidX.Camera.Lifecycle;
using AndroidX.Core.Content;

namespace MomentumGroves.Mobile.Views;

public partial class FoodScannerPage
{
    /// <summary>Unbinds CameraX after ZXing's pending connection, even when Back was pressed during startup.</summary>
    private void ReleasePreview()
    {
        _reader.Handler?.DisconnectHandler();
        var context = Android.App.Application.Context;
        var provider = ProcessCameraProvider.GetInstance(context);
        provider.AddListener(new Java.Lang.Runnable(() => UnbindCamera(provider)),
            ContextCompat.GetMainExecutor(context));
    }

    /// <summary>Releases the provider on the main thread once initialization has finished.</summary>
    /// <param name="provider">The completed CameraX initialization request.</param>
    private static void UnbindCamera(Java.Util.Concurrent.IFuture provider)
    {
        try
        {
            if (provider.Get() is ProcessCameraProvider camera)
            {
                camera.UnbindAll();
            }
        }
        catch (Java.Util.Concurrent.ExecutionException error)
        {
            System.Diagnostics.Trace.TraceWarning(
                $"CameraX initialization failed before preview cleanup: {error.GetType().Name}");
        }
    }
}
