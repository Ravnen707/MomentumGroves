using Android.Runtime;
using AndroidX.Camera.Lifecycle;
using AndroidX.Camera.View;
using AndroidX.Core.Content;
using MomentumGroves.Mobile.Models;
using MomentumGroves.Mobile.Service;

namespace MomentumGroves.Mobile.Views;

public partial class FoodScannerPage
{
    /// <summary>Copies the displayed, rotation-corrected CameraX frame before leaving the UI thread.</summary>
    /// <returns>Label values read locally from this frame.</returns>
    private async Task<List<LabelColumn>> ReadFrameAsync()
    {
        if (_reader.Handler?.PlatformView is not PreviewView preview || preview.Bitmap is not { } bitmap)
        {
            return [];
        }

        using (bitmap)
        {
            return await Task.Run(() => NutritionLabel.Read(DecodeWords(Recognize(bitmap))));
        }
    }

    /// <summary>Calls the packaged Java reader directly on the recognition worker.</summary>
    /// <param name="frame">The upright preview bitmap owned by the caller.</param>
    /// <returns>The recognized word boxes, or an empty string for a blank frame.</returns>
    private static string Recognize(Android.Graphics.Bitmap frame)
    {
        var reader = JNIEnv.FindClass("dk/momentumgroves/scanning/LabelReader");
        try
        {
            var method = JNIEnv.GetStaticMethodID(reader, "recognize", "(Landroid/graphics/Bitmap;)Ljava/lang/String;");
            var result = JNIEnv.CallStaticObjectMethod(reader, method, new JValue[] { new(frame) });
            return JNIEnv.GetString(result, JniHandleOwnership.TransferLocalRef) ?? "";
        }
        finally
        {
            JNIEnv.DeleteGlobalRef(reader);
            GC.KeepAlive(frame);
        }
    }

    /// <summary>Decodes the word boxes produced by the Android text recognizer.</summary>
    /// <param name="text">Tab-delimited word coordinates and text.</param>
    /// <returns>Recognized words with their preview positions.</returns>
    private static IEnumerable<LabelWord> DecodeWords(string text)
    {
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Split('\t', 5);
            if (fields.Length == 5 && int.TryParse(fields[0], out var left) && int.TryParse(fields[1], out var right) &&
                int.TryParse(fields[2], out var center) && int.TryParse(fields[3], out var height))
            {
                yield return new LabelWord(left, right, center, height, fields[4]);
            }
        }
    }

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