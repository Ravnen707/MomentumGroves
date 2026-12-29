using System.Net;
using MomentumGroves.Models;

namespace MomentumGroves.Service;

internal sealed class WebUpdateService
{
    private const string CheckAction = "check";
    private const string InstallAction = "install";
    private const string ReadyState = "ready";

    private readonly WebReleaseSource _source;
    private readonly WebInstaller _installer;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly string _profile;
    private readonly Version _current = WebInstaller.RunningVersion();
    private readonly object _sync = new();
    private WebRelease? _release;
    private WebUpdateStatus _status;
    private DateTimeOffset _nextManual;
    private bool _busy;
    private Task _operation = Task.CompletedTask;

    /// <summary>
    /// Connects the anonymous feed and installer to the standalone process lifetime.
    /// </summary>
    /// <param name="source">GitHub feed and download client.</param>
    /// <param name="installer">Installer initialized before loading dotenv.</param>
    /// <param name="lifetime">Graceful shutdown coordinator.</param>
    /// <param name="environment">Standalone profile location.</param>
    public WebUpdateService(WebReleaseSource source, WebInstaller installer, IHostApplicationLifetime lifetime,
        IWebHostEnvironment environment)
    {
        _source = source;
        _installer = installer;
        _lifetime = lifetime;
        _profile = environment.ContentRootPath;
        _status = new WebUpdateStatus(_current.ToString(), "idle", "No check yet.");
    }

    /// <summary>
    /// Reports an immutable snapshot without starting any network operation.
    /// </summary>
    /// <returns>Current version, action state and progress.</returns>
    internal WebUpdateStatus Snapshot()
    {
        lock (_sync)
        {
            return _status;
        }
    }

    /// <summary>
    /// Confirms startup and schedules at most one automatic check per rolling day across restarts.
    /// </summary>
    internal void Started()
    {
        lock (_sync)
        {
            if (_current == new Version(0, 0))
            {
                Set("disabled", "Local development build. Web updates are disabled.");
                return;
            }

            var result = _installer.Finish();
            _status = _status with
            {
                Installation = result.Message,
                InstallationSeverity = result.Severity,
                RecoveryRequired = result.Severity is "warning" or "error"
            };
            try
            {
                var stamp = Path.Combine(_profile, "web-update-check");
                if (File.Exists(stamp) && DateTime.UtcNow - File.GetLastWriteTimeUtc(stamp) < TimeSpan.FromDays(1))
                {
                    var cached = File.ReadAllText(stamp);
                    if (WebDistribution.TryReleaseVersion(cached, out var version) && version > _current)
                    {
                        _status = _status with
                        {
                            Message = "Previously found an update. Check again to confirm.",
                            Available = version.ToString()
                        };
                    }
                    else
                    {
                        Set("idle", "Automatic check deferred. Check manually for current availability.");
                    }

                    return;
                }

                Start(CheckAction, null);
            }
            catch (Exception)
            {
                Set("idle", "Automatic check unavailable. Try a manual check.");
            }
        }
    }

    /// <summary>
    /// Serializes update actions and lets one desktop page claim a completed installation notice.
    /// </summary>
    /// <param name="action">Check, download, install or acknowledge command.</param>
    /// <param name="version">Displayed update version or the installed version being acknowledged.</param>
    /// <returns>Whether the operation was accepted or the success notice was claimed.</returns>
    internal bool Start(string action, string? version)
    {
        lock (_sync)
        {
            if (action == "acknowledge")
            {
                if (_status.InstallationSeverity != "success" || version != _status.Current)
                {
                    return false;
                }

                _status = _status with { Installation = null, InstallationSeverity = null };
                return true;
            }

            if (_busy || _status.State == "disabled" || _lifetime.ApplicationStopping.IsCancellationRequested)
            {
                return false;
            }

            if (action == CheckAction && _status.State != ReadyState)
            {
                if (DateTimeOffset.UtcNow < _nextManual)
                {
                    _status = _status with { Message = "Please wait a minute before checking GitHub again." };
                    return false;
                }

                _nextManual = DateTimeOffset.UtcNow.AddMinutes(1);
                Set("checking", "Checking GitHub Releases…");
            }
            else if (action == "download" && !_status.RecoveryRequired &&
                     _status.State == "available" && _release?.Version.ToString() == version)
            {
                Set("downloading", "Preparing a separate download folder…", 0);
            }
            else if (action == InstallAction && _status.State == ReadyState && _release?.Version.ToString() == version)
            {
                if (!FridaUpdateService.InstallLock.Wait(0, CancellationToken.None))
                {
                    Set(ReadyState, "Wait for the Frida installation to finish before restarting.");
                    return false;
                }

                _status = _status with { Installation = null, InstallationSeverity = null };
                Set("installing", "Verifying files before shutdown and automatic restart…");
            }
            else
            {
                return false;
            }

            _busy = true;
            _operation = Task.Run(() => ExecuteAsync(action), CancellationToken.None);
            return true;
        }
    }

    /// <summary>
    /// Drains cancelled work and removes unapproved staging files on ordinary application exit.
    /// </summary>
    /// <returns>A task completed once the host has relinquished staging.</returns>
    internal async Task CloseAsync()
    {
        Task operation;
        lock (_sync)
        {
            operation = _operation;
        }

        await operation;
        try
        {
            _installer.Discard();
        }
        catch (Exception error)
        {
            WebUpdateCleanup.Log("shutdown staging cleanup", error);
        }
    }

    /// <summary>
    /// Executes one operation and maps failures to safe, actionable messages without leaking request URLs.
    /// </summary>
    /// <param name="action">Previously accepted operation.</param>
    /// <returns>A task completed after status publication or graceful shutdown request.</returns>
    private async Task ExecuteAsync(string action)
    {
        var handingOff = false;
        (string State, string Message)? completed = null;
        var stage = "release check";
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.ApplicationStopping);
            if (action == CheckAction)
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(45));
                var stamp = Path.Combine(_profile, "web-update-check");
                SaveCheck(stamp, "");
                _release = await _source.LatestAsync(timeout.Token);
                SaveCheck(stamp, _release?.Version.ToString() ?? "");
                if (_release is not null && _release.Version > _current)
                {
                    completed = ("available", $"Web {_release.Version} is available.");
                }
                else
                {
                    completed = ("current", "Web is up to date.");
                }
            }
            else if (action == "download")
            {
                timeout.CancelAfter(TimeSpan.FromMinutes(15));
                await DownloadAsync(timeout.Token, value => stage = value);
                completed = (ReadyState,
                    $"Web {_release!.Version} is ready. Save work in every tab before installing.");
            }
            else
            {
                stage = "installation handoff";
                await _installer.HandOffAsync(_release!.Version);
                handingOff = true;
                _lifetime.StopApplication();
            }
        }
        catch (Exception error)
        {
            WebUpdateCleanup.Log(stage, error);
            HandleUpdateFailure(action, error);
        }
        finally
        {
            if (!handingOff)
            {
                if (action == InstallAction)
                {
                    FridaUpdateService.InstallLock.Release();
                }

                lock (_sync)
                {
                    // Publish actionable states only after the archive closes and commands can be accepted.
                    _busy = false;
                    if (completed is { } result)
                    {
                        Set(result.State, result.Message);
                    }
                }
            }
        }
    }

    /// <summary>Stages the release and identifies the active validation step for failure diagnostics.</summary>
    /// <param name="token">Transfer deadline and shutdown cancellation.</param>
    /// <param name="reportStage">Records the current operation for the failure handler.</param>
    /// <returns>A task completed once the candidate and worker are verified.</returns>
    private async Task DownloadAsync(CancellationToken token, Action<string> reportStage)
    {
        reportStage("installed validation");
        await using var file = _installer.Begin(_profile);
        reportStage("download verification");
        await _source.DownloadAsync(_release!, file, percent => Set("downloading", $"Downloading… {percent}%", percent),
            token);
        Set("validating", "Validating archive, application version and files…");
        reportStage("archive validation");
        _installer.Extract(file);
        reportStage("candidate and worker validation");
        _installer.Validate(_release!);
    }

    /// <summary>
    /// Reports a sanitized update failure and attempts to remove the staging files.
    /// </summary>
    /// <param name="action">The requested update operation.</param>
    /// <param name="error">The original failure used for classification.</param>
    private void HandleUpdateFailure(string action, Exception error)
    {
        var reason = error switch
        {
            HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests } =>
                "GitHub denied access or reached its request limit. Try later.",
            HttpRequestException or OperationCanceledException => "Connection or timeout error. Try later.",
            InvalidDataException => "Release or application files failed validation.",
            IOException or UnauthorizedAccessException =>
                "Check free space, permissions, locked files and the .web-update folder.",
            _ => "Invalid metadata or unexpected failure. See Windows.md."
        };
        var operation = action switch
        {
            CheckAction => "Update check unavailable",
            InstallAction => "Installation failed",
            _ => "Download failed"
        };
        if (action == InstallAction)
        {
            lock (_sync)
            {
                _status = _status with
                {
                    Installation = "Installation failed before restart.", InstallationSeverity = "error"
                };
            }
        }

        Set("idle", $"{operation}. {reason}");
        try
        {
            _installer.Discard();
        }
        catch (Exception cleanupError)
        {
            WebUpdateCleanup.Log("staging cleanup", cleanupError);
            Set("idle", $"{operation}. Staging cleanup failed. See Windows.md.");
        }
    }

    /// <summary>
    /// Atomically records the check attempt without writing through an existing filesystem link.
    /// </summary>
    /// <param name="stamp">Dedicated profile timestamp file.</param>
    /// <param name="version">Optional display hint, never a download source.</param>
    private static void SaveCheck(string stamp, string version)
    {
        var temporary = stamp + "." + Guid.NewGuid().ToString("N");
        using (var stream = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(System.Text.Encoding.ASCII.GetBytes(version));
        }

        File.Move(temporary, stamp, true);
    }

    /// <summary>
    /// Publishes consistent progress and clears stale offers on unsuccessful checks.
    /// </summary>
    /// <param name="state">Action state understood by Admin.</param>
    /// <param name="message">Safe status text.</param>
    /// <param name="progress">Optional download percentage.</param>
    private void Set(string state, string message, int? progress = null)
    {
        lock (_sync)
        {
            var available = state is "available" or "downloading" or "validating" or ReadyState or "installing"
                ? _release?.Version.ToString()
                : null;
            _status = new WebUpdateStatus(_current.ToString(), state, message, available, progress,
                _status.Installation, _status.InstallationSeverity, _status.RecoveryRequired);
        }
    }
}
