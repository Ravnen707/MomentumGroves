using Android.Content;
using Android.Content.PM;
using MomentumGroves.Mobile.DTO;
using Context = Android.App.Application;

namespace MomentumGroves.Mobile;

internal static class UpdateInstaller
{
    internal static bool Allowed => !OperatingSystem.IsAndroidVersionAtLeast(26) || Context.Context.PackageManager!.CanRequestPackageInstalls();

    /// <summary>
    /// Requires a compatible higher build of this package with exactly the installed application's current signer.
    /// </summary>
    /// <param name="path">Verified APK in the application cache.</param>
    /// <param name="release">Expected version and build from the selected feed.</param>
    internal static void Verify(string path, UpdateRelease release)
    {
        var manager = Context.Context.PackageManager!;
        var id = AppInfo.PackageName;
#pragma warning disable CA1422
        var flags = OperatingSystem.IsAndroidVersionAtLeast(28) ? PackageInfoFlags.SigningCertificates : PackageInfoFlags.Signatures;
        var installed = manager.GetPackageInfo(id, flags)!;
        var archive = manager.GetPackageArchiveInfo(path, flags);
        if (archive?.ApplicationInfo == null || archive.ApplicationInfo.MinSdkVersion > (int)Android.OS.Build.VERSION.SdkInt ||
            archive.PackageName != id || archive.VersionName != release.Version ||
            Code(archive) != release.Build || Code(installed) >= release.Build)
        {
            throw new InvalidDataException("Invalid package, wrong application or outdated version.");
        }

        var current = Signers(installed);
        var proposed = Signers(archive);
        if (current.Length != 1 || !current.SequenceEqual(proposed))
        {
            throw new InvalidDataException("Signing certificates differ. Keep the existing installation.");
        }
    }

    /// <summary>Reads the full Android version code where available.</summary>
    /// <param name="info">Package metadata.</param>
    /// <returns>Comparable build number.</returns>
    private static long Code(PackageInfo info)
    {
        return OperatingSystem.IsAndroidVersionAtLeast(28) ? info.LongVersionCode : info.VersionCode;
    }

    /// <summary>Normalizes current signers without accepting previous keys.</summary>
    /// <param name="info">Signed package metadata.</param>
    /// <returns>Sorted certificate encodings.</returns>
    private static string[] Signers(PackageInfo info)
    {
        var signatures = OperatingSystem.IsAndroidVersionAtLeast(28) ? info.SigningInfo?.GetApkContentsSigners() : info.Signatures;
        return signatures?.Select(signature => signature.ToCharsString()!).Order(StringComparer.Ordinal).ToArray() ?? [];
    }
#pragma warning restore CA1422

    /// <summary>Opens the per-app install permission screen.</summary>
    internal static void RequestPermission()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            return;
        }
        var uri = Android.Net.Uri.Parse("package:" + AppInfo.PackageName);
        Platform.CurrentActivity!.StartActivity(new Intent(Android.Provider.Settings.ActionManageUnknownAppSources, uri));
    }

    /// <summary>Grants the installer temporary read access to the verified APK.</summary>
    /// <param name="path">Private APK file.</param>
    internal static void Launch(string path)
    {
        var activity = Platform.CurrentActivity!;
        var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(activity, AppInfo.PackageName + ".updates", new Java.IO.File(path));
        var intent = new Intent(Intent.ActionView);
        intent.SetDataAndType(uri, "application/vnd.android.package-archive");
        intent.AddFlags(ActivityFlags.GrantReadUriPermission);
        activity.StartActivity(intent);
    }
}
