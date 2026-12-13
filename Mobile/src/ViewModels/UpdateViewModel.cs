using MomentumGroves.Mobile.DTO;
using MomentumGroves.Mobile.Service;

namespace MomentumGroves.Mobile.ViewModels;

/// <summary>Coordinates update checks, verified downloads and the handoff to the Android package installer.</summary>
/// <param name="service">Client that reads the configured feed and downloads the selected APK.</param>
internal sealed class UpdateViewModel(UpdateService service)
{
    private const string PendingKey = "updates.requested";
    private const string CheckKey = "updates.checked";
    private bool _ready;
    private bool _permission;
    private bool _requested;

    /// <summary>Notifies the page when operation state or download progress changes.</summary>
    internal event Action? Changed;

    /// <summary>Gets the release returned by the latest successful feed request, if available.</summary>
    internal UpdateRelease? Latest { get; private set; }

    /// <summary>Gets whether a check or installation workflow is running.</summary>
    internal bool Busy { get; private set; }

    /// <summary>Gets whether the published build is newer than the installed package.</summary>
    internal bool Available => Latest?.Build > UpdateService.Installed;

    /// <summary>Gets whether an active operation or an Android handoff prevents another request.</summary>
    internal bool Blocked => Busy || _permission || _requested;

    /// <summary>Gets whether the downloaded APK passed verification on the last installation attempt.</summary>
    internal bool Ready => _ready;

    /// <summary>Gets the number of bytes received, or null when download progress is inactive.</summary>
    internal long? Downloaded { get; private set; }

    /// <summary>Gets the current update message displayed to the user.</summary>
    internal string Status { get; private set; } = "Ready to check for updates";

    /// <summary>Gets the local time of the last attempted check, or Never before the first check.</summary>
    internal string LastCheck => Preferences.Get(CheckKey, "Never");

    /// <summary>Gets the installed display version and Android build number.</summary>
    internal string Installed => $"{AppInfo.VersionString} ({AppInfo.BuildString})";

    /// <summary>
    /// Confirms a requested installation only after a new process sees the expected build.
    /// </summary>
    /// <returns>Optional startup notice.</returns>
    internal string? Start()
    {
        var pending = Preferences.Get(PendingKey, 0);
        Preferences.Remove(PendingKey);
        UpdateService.Cleanup();
        if (pending == UpdateService.Installed)
        {
            Status = $"Update installed · {Installed}";
            return Status;
        }

        if (pending > 0)
        {
            Status = "Requested build was not confirmed. Check for updates again.";
        }

        return null;
    }

    /// <summary>Reconciles installer and permission returns without assuming success.</summary>
    internal void Resume()
    {
        if (_permission || _requested)
        {
            Status = _requested ? "Installation not confirmed. If cancelled, tap Install again." :
                UpdateInstaller.Allowed ? "Ready to install" : "Installation permission denied. Tap Install to retry.";
            _permission = _requested = false;
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// Checks the latest published build on demand.
    /// </summary>
    /// <returns>Completion of the check.</returns>
    internal Task CheckAsync()
    {
        return RunAsync(async () =>
        {
            Latest = null;
            _ready = false;
            Preferences.Set(CheckKey, DateTime.Now.ToString("g"));
            Show("Checking for updates…");
            Latest = await service.CheckAsync();
            Show(Latest == null ? "No releases available" :
                Available ? "Update available" :
                Latest.Build == UpdateService.Installed ? "Application is up to date" :
                "Published build is older. Keeping installed version.");
        });
    }

    /// <summary>
    /// Downloads once and revalidates on every installation attempt.
    /// </summary>
    /// <param name="confirm">Page confirmation dialog.</param>
    /// <returns>Completion of the handoff or cancellation.</returns>
    internal Task InstallAsync(Func<Task<bool>> confirm)
    {
        return RunAsync(async () =>
        {
            if (!Available || Latest is not { } release)
            {
                return;
            }

            if (!_ready || !File.Exists(UpdateService.Package))
            {
                Downloaded = 0;
                Show("Downloading update…");
                var progress = new Progress<long>(bytes =>
                {
                    if (Downloaded.HasValue)
                    {
                        Downloaded = bytes;
                        Changed?.Invoke();
                    }
                });
                await service.DownloadAsync(release, progress);
            }

            Downloaded = null;
            Show("Verifying downloaded update…");
            await Task.Run(() => UpdateService.Verify(release));
            _ready = true;
            Show("Ready to install");
            if (!await confirm())
            {
                Show("Installation cancelled. Ready to install.");
                return;
            }

            if (!UpdateInstaller.Allowed)
            {
                _permission = true;
                Show("Allow installs from this app, then return and tap Install.");
                UpdateInstaller.RequestPermission();
                return;
            }

            Preferences.Set(PendingKey, release.Build);
            UpdateInstaller.Launch(UpdateService.Package);
            _requested = true;
            Show("Installation requested");
        });
    }

    /// <summary>
    /// Serializes operations and restores usable controls on failure.
    /// </summary>
    /// <param name="operation">Update operation to execute.</param>
    /// <returns>Completion including failure handling.</returns>
    private async Task RunAsync(Func<Task> operation)
    {
        if (Blocked)
        {
            return;
        }

        Busy = true;
        try
        {
            await operation();
        }
        catch (Exception error)
        {
            _permission = _requested = _ready = false;
            UpdateService.Cleanup();
            var stage = Downloaded.HasValue ? "Download failed. " : Latest == null ? "Update check failed. " : "Update failed. ";
            Status = stage + (error switch
            {
                HttpRequestException or OperationCanceledException =>
#if PRIVATE_UPDATES
                    "Check Wi-Fi, PC, certificate and server.",
#else
                    "Cannot reach GitHub. Check your connection and retry.",
#endif
                InvalidDataException => error.Message,
                IOException => "Check free space and connection, then retry.",
                _ => "Check the release and installation permissions, then retry."
            });
        }
        finally
        {
            Busy = false;
            Downloaded = null;
            Changed?.Invoke();
        }
    }

    /// <summary>Publishes the current operation state.</summary>
    /// <param name="message">User-facing status.</param>
    private void Show(string message)
    {
        Status = message;
        Changed?.Invoke();
    }
}
