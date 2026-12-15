using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using MomentumGroves.Models;

namespace MomentumGroves.Service;

internal sealed class WebInstaller
{
    private const string Suffix = ".web-update";
    private const string Worker = "worker";
    private const uint Synchronize = 0x00100000;
    private const uint QueryLimitedInformation = 0x1000;
    private const uint MoveWriteThrough = 0x8;
    private const uint WaitTimeout = 0x102;
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(30);
    private readonly ProcessStartInfo _start;
    private readonly string _root = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
    private string? _candidateHash;
    private string? _installedHash;
    private bool _ownsStage;
    internal string Workspace => _root + Suffix;
    internal string Candidate => Path.Combine(Workspace, "candidate");
    private string Previous => Path.Combine(Workspace, "previous");
    private string Helper => Path.Combine(Workspace, Worker);

    /// <summary>
    /// Captures the launch environment before private dotenv values are loaded into the host.
    /// </summary>
    internal WebInstaller()
    {
        _start = new ProcessStartInfo(Path.Combine(Helper, WebDistribution.Executable))
        {
            WorkingDirectory = Helper,
            UseShellExecute = false,
            RedirectStandardInput = true,
            ArgumentList = { "--apply-web-update" }
        };
        _ = _start.Environment;
    }

    /// <summary>
    /// Computes the version embedded by standalone publication, independent of writable JSON.
    /// </summary>
    /// <returns>Two numeric version components from the running assembly.</returns>
    internal static Version RunningVersion()
    {
        var version = typeof(WebInstaller).Assembly.GetName().Version!;
        return new Version(version.Major, version.Minor);
    }

    /// <summary>
    /// Rejects overlapping storage and reserves an empty sibling directory without merging existing data.
    /// </summary>
    /// <param name="profile">Persistent content root held by the host.</param>
    /// <returns>An exclusive temporary archive removed on close.</returns>
    internal FileStream Begin(string profile)
    {
        CheckLocation(_root, profile);
        _installedHash = WebDistribution.Verify(_root, RunningVersion());
        if (Directory.Exists(Workspace))
        {
            throw new IOException();
        }

        var temporary = Directory.CreateDirectory(Workspace + "-" + Guid.NewGuid().ToString("N"));
        try
        {
            temporary.MoveTo(Workspace);
        }
        catch
        {
            temporary.Delete();
            throw;
        }
        _ownsStage = true;
        Directory.CreateDirectory(Candidate);
        return new FileStream(Path.Combine(Workspace, "payload.zip"), FileMode.CreateNew, FileAccess.ReadWrite,
            FileShare.None, 81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
    }

    /// <summary>
    /// Keeps the replaceable directory outside persistent storage and disallows redirected ancestors.
    /// </summary>
    /// <param name="root">Executable directory.</param>
    /// <param name="profile">User data directory.</param>
    private static void CheckLocation(string root, string profile)
    {
        WebDistribution.CheckParents(new DirectoryInfo(root));
        WebDistribution.CheckParents(new DirectoryInfo(profile));
        var data = Path.TrimEndingDirectorySeparator(profile) + "\\";
        var app = root + "\\";
        if (app.StartsWith(data, StringComparison.OrdinalIgnoreCase) || data.StartsWith(app, StringComparison.OrdinalIgnoreCase) ||
            data.StartsWith(root + Suffix + "\\", StringComparison.OrdinalIgnoreCase) || root.StartsWith(@"\\", StringComparison.Ordinal))
        {
            throw new InvalidDataException();
        }
    }

    /// <summary>
    /// Pins both complete distributions before exposing the installation action.
    /// </summary>
    /// <param name="release">Verified GitHub release.</param>
    internal void Validate(WebRelease release)
    {
        _candidateHash = WebDistribution.Verify(Candidate, release.Version);
        if (WebDistribution.Verify(_root, RunningVersion()) != _installedHash)
        {
            throw new InvalidDataException();
        }

        foreach (var file in WebDistribution.Files(_root))
        {
            var destination = Path.Combine(Helper, Path.GetRelativePath(_root, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }

        if (WebDistribution.Verify(Helper, RunningVersion()) != _installedHash)
        {
            throw new InvalidDataException();
        }
    }

    /// <summary>
    /// Removes only the staging tree created by this host before handoff.
    /// </summary>
    internal void Discard()
    {
        if (_ownsStage)
        {
            WebDistribution.CheckParents(new DirectoryInfo(Workspace));
            Directory.Delete(Workspace, true);
            _ownsStage = false;
        }
    }

    /// <summary>
    /// Waits for the separate helper to acquire its gate and pin this process before allowing shutdown.
    /// </summary>
    /// <param name="version">Explicitly approved candidate version.</param>
    /// <returns>A task completed when the helper owns the transaction.</returns>
    internal async Task HandOffAsync(Version version)
    {
        if (!_ownsStage || WebDistribution.Verify(Helper, RunningVersion()) != _installedHash ||
            WebDistribution.Verify(Candidate, version) != _candidateHash)
        {
            throw new InvalidDataException();
        }

        using var worker = Process.Start(_start) ?? throw new IOException();
        using var host = Process.GetCurrentProcess();
        if (!DuplicateHandle(host.SafeHandle, host.SafeHandle, worker.SafeHandle, out var remoteHandle,
                Synchronize | QueryLimitedInformation, false, 0))
        {
            worker.StandardInput.Close();
            throw new IOException();
        }

        await worker.StandardInput.WriteLineAsync($"{remoteHandle.ToInt64()} {version} {_installedHash} {_candidateHash}");
        using var timeout = new CancellationTokenSource(HandshakeTimeout);
        while (!File.Exists(Path.Combine(Workspace, "armed")))
        {
            if (worker.HasExited)
            {
                throw new IOException();
            }

            await Task.Delay(100, timeout.Token);
        }

        timeout.Token.ThrowIfCancellationRequested();
        if (worker.HasExited)
        {
            throw new IOException();
        }

        await worker.StandardInput.WriteLineAsync("commit");
        _ownsStage = false;
    }

    /// <summary>
    /// Acquires the cross-process update gate also checked when a normal desktop instance starts.
    /// </summary>
    /// <param name="profile">Private user profile.</param>
    /// <returns>The exclusive gate handle.</returns>
    internal static FileStream Gate(string profile)
    {
        return File.Open(Path.Combine(profile, "web-update.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    /// <summary>
    /// Runs only from the fixed sibling worker location and requires a live matching host and private stdin handoff.
    /// </summary>
    /// <returns>Zero after launching the verified replacement, otherwise a recovery exit code.</returns>
    internal static int Apply()
    {
        var helper = new DirectoryInfo(AppContext.BaseDirectory);
        var workspace = helper.Parent?.FullName;
        if (!Console.IsInputRedirected || helper.Name != Worker || workspace is null || !workspace.EndsWith(Suffix, StringComparison.Ordinal))
        {
            return 1;
        }

        var root = workspace[..^Suffix.Length];
        var profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MomentumGroves", "Web");
        var executable = Path.Combine(root, WebDistribution.Executable);
        var failure = "Installation failed before replacement. Reopen MomentumGroves and see Windows.md.";
        try
        {
            CheckLocation(root, profile);
            WebDistribution.CheckParents(helper);
            var fields = Console.ReadLine()!.Split(' ');
            using var parent = new SafeProcessHandle(new IntPtr(long.Parse(fields[0])), ownsHandle: true);
            var version = Version.Parse(fields[1]);
            var image = new StringBuilder(32768);
            var length = image.Capacity;
            if (fields.Length != 4 || version <= RunningVersion() || version.Build != -1 ||
                parent.IsInvalid || !QueryFullProcessImageNameW(parent, 0, image, ref length) ||
                !string.Equals(image.ToString(), executable, StringComparison.OrdinalIgnoreCase) || WaitForSingleObject(parent, 0) != WaitTimeout)
            {
                return 1;
            }

            using (Gate(profile))
            {
                File.Open(Path.Combine(workspace, "armed"), FileMode.CreateNew).Dispose();
                // Redirected console reads can block synchronously. Only the worker's main thread can authorize replacement.
                var commit = Task.Run(Console.ReadLine);
                if (!commit.Wait(HandshakeTimeout))
                {
                    return 1;
                }

                if (commit.Result != "commit" || WaitForSingleObject(parent, 180000) != 0 ||
                    !GetExitCodeProcess(parent, out var exitCode) || exitCode != 0)
                {
                    throw new IOException();
                }

                using var instance = File.Open(Path.Combine(profile, "instance.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                failure = "Replacement failed. Check the original folder and .web-update\\previous before reopening. See Windows.md.";
                Replace(root, workspace, version, fields[2], fields[3]);
            }

            failure = "Installed files verified but launch failed. Open MomentumGroves.exe manually. See Windows.md.";
            using var child = Process.Start(new ProcessStartInfo(executable) { WorkingDirectory = root, UseShellExecute = false })
                ?? throw new IOException();
            failure = "Startup failed or is still pending. Keep the previous files and check database compatibility. See Windows.md.";
            for (var attempt = 0; attempt < 1200; attempt++)
            {
                if (File.Exists(Path.Combine(workspace, "started")))
                {
                    File.Open(Path.Combine(workspace, "acknowledged"), FileMode.CreateNew).Dispose();
                    return 0;
                }

                if (child.WaitForExit(100))
                {
                    break;
                }
            }
        }
        catch (Exception)
        {
            // Diagnostics must not include the environment, command line or private file paths.
        }

        Console.Error.WriteLine(failure);
        if (OperatingSystem.IsWindows())
        {
            ShowFailure(IntPtr.Zero, failure, "MomentumGroves Web update", 0x10);
        }

        return 1;
    }

    /// <summary>
    /// Gives the worker a restricted handle to the exact host process before it can shut down.
    /// </summary>
    /// <param name="source">Process owning the original handle.</param>
    /// <param name="handle">Host process handle to duplicate.</param>
    /// <param name="target">Newly launched worker.</param>
    /// <param name="duplicate">Handle value valid only in the worker.</param>
    /// <param name="access">Wait and limited query rights.</param>
    /// <param name="inherit">Whether descendants can inherit the duplicate.</param>
    /// <param name="options">Zero to apply the requested rights.</param>
    /// <returns>Whether the worker received the handle.</returns>
    [DllImport("kernel32.dll")]
    private static extern bool DuplicateHandle(SafeProcessHandle source, SafeProcessHandle handle, SafeProcessHandle target,
        out IntPtr duplicate, uint access, bool inherit, uint options);

    /// <summary>
    /// Reads the executable path through the same handle used to confirm host exit.
    /// </summary>
    /// <param name="process">Duplicated host handle.</param>
    /// <param name="flags">Zero for a Windows path.</param>
    /// <param name="image">Destination for the full executable path.</param>
    /// <param name="length">Buffer capacity on entry and character count on success.</param>
    /// <returns>Whether the path was retrieved.</returns>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags, StringBuilder image, ref int length);

    /// <summary>
    /// Checks host liveness or waits for shutdown without resolving a process ID.
    /// </summary>
    /// <param name="process">Duplicated host handle.</param>
    /// <param name="milliseconds">Maximum wait, or zero to poll.</param>
    /// <returns>Zero on exit, WAIT_TIMEOUT while running, or a failure code.</returns>
    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(SafeProcessHandle process, uint milliseconds);

    /// <summary>
    /// Reads the terminated host's exit status before replacement.
    /// </summary>
    /// <param name="process">Signalled host handle.</param>
    /// <param name="code">Host exit code on success.</param>
    /// <returns>Whether Windows supplied the exit code.</returns>
    [DllImport("kernel32.dll")]
    private static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint code);

    /// <summary>
    /// Publishes the flushed transaction record by same-directory rename without replacing an existing record.
    /// </summary>
    /// <param name="source">Closed pending receipt.</param>
    /// <param name="destination">Stable receipt path.</param>
    /// <param name="flags">Write-through move flag.</param>
    /// <returns>Whether the rename completed.</returns>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool MoveFileExW(string source, string destination, uint flags);

    /// <summary>
    /// Shows a local recovery diagnostic even when the previous host console has closed.
    /// </summary>
    /// <param name="owner">Optional parent window.</param>
    /// <param name="text">Sanitized recovery instructions.</param>
    /// <param name="caption">Window title.</param>
    /// <param name="style">Windows error dialog flags.</param>
    /// <returns>The selected dialog button.</returns>
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int ShowFailure(IntPtr owner, string text, string caption, uint style);

    /// <summary>
    /// Swaps complete same-volume directories and restores the old files only before any new host can run.
    /// </summary>
    /// <param name="root">Original stable application path.</param>
    /// <param name="workspace">Fixed transaction sibling.</param>
    /// <param name="version">Approved release version.</param>
    /// <param name="oldHash">Original inventory fingerprint.</param>
    /// <param name="newHash">Staged inventory fingerprint.</param>
    private static void Replace(string root, string workspace, Version version, string oldHash, string newHash)
    {
        var previous = Path.Combine(workspace, "previous");
        var candidate = Path.Combine(workspace, "candidate");
        if (WebDistribution.Verify(root, RunningVersion()) != oldHash || WebDistribution.Verify(candidate, version) != newHash)
        {
            throw new InvalidDataException();
        }

        // Publish the complete transaction record before either directory can change names.
        var pending = Path.Combine(workspace, "pending");
        using (var receipt = File.Open(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            receipt.Write(Encoding.ASCII.GetBytes($"{version} {RunningVersion()} {oldHash} {newHash}"));
            receipt.Flush(true);
        }

        if (!MoveFileExW(pending, Path.Combine(workspace, "installed"), MoveWriteThrough))
        {
            throw new IOException();
        }

        Directory.Move(root, previous);
        try
        {
            Directory.Move(candidate, root);
            if (WebDistribution.Verify(root, version) != newHash)
            {
                throw new InvalidDataException();
            }
        }
        catch
        {
            if (Directory.Exists(root) && !Directory.Exists(candidate))
            {
                Directory.Move(root, candidate);
            }

            Directory.Move(previous, root);
            throw;
        }
    }

    /// <summary>
    /// Prevents launching recovery copies and checks interrupted replacements before provider initialization.
    /// </summary>
    /// <param name="profile">Persistent profile to exclude from the transaction.</param>
    internal void CheckStartup(string profile)
    {
        if (Directory.GetParent(_root)?.Name.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase) == true)
        {
            throw new InvalidDataException();
        }

        if (Directory.Exists(Workspace))
        {
            CheckLocation(_root, profile);
            WebDistribution.CheckParents(new DirectoryInfo(Workspace));
            if (Directory.Exists(Previous))
            {
                var fields = File.ReadAllText(Path.Combine(Workspace, "installed")).Split(' ');
                if (fields[0] != RunningVersion().ToString() || WebDistribution.Verify(_root, RunningVersion()) != fields[3])
                {
                    throw new InvalidDataException();
                }
            }
        }
    }

    /// <summary>
    /// Confirms startup after initialization and retires only unchanged recovery copies once the worker exits.
    /// </summary>
    /// <returns>A status for Admin, or null when no transaction exists.</returns>
    internal string? Finish()
    {
        if (!Directory.Exists(Workspace))
        {
            return null;
        }

        try
        {
            WebDistribution.CheckParents(new DirectoryInfo(Workspace));
            var installed = Path.Combine(Workspace, "installed");
            var fields = File.ReadAllText(installed).Split(' ');
            var old = Version.Parse(fields[1]);
            if (fields[0] != RunningVersion().ToString() || WebDistribution.Verify(_root, RunningVersion()) != fields[3] ||
                WebDistribution.Verify(Previous, old) != fields[2] || WebDistribution.Verify(Helper, old) != fields[2])
            {
                throw new InvalidDataException();
            }

            var started = Path.Combine(Workspace, "started");
            var acknowledged = Path.Combine(Workspace, "acknowledged");
            File.Open(started, FileMode.OpenOrCreate).Dispose();
            var workerReleased = false;
            for (var attempt = 0; attempt < 50; attempt++)
            {
                if (!File.Exists(acknowledged))
                {
                    Thread.Sleep(100);
                    continue;
                }

                try
                {
                    using var access = File.Open(Path.Combine(Helper, WebDistribution.Executable), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                    workerReleased = true;
                    break;
                }
                catch (IOException)
                {
                    Thread.Sleep(100);
                }
            }

            if (!workerReleased)
            {
                return "Web started. Recovery files retained because worker shutdown was not confirmed. See Windows.md.";
            }

            Directory.Delete(Previous, true);
            Directory.Delete(Helper, true);
            File.Delete(acknowledged);
            File.Delete(started);
            File.Delete(installed);
            File.Delete(Path.Combine(Workspace, "armed"));
            Directory.Delete(Workspace);
            return $"Web {RunningVersion()} installed successfully.";
        }
        catch (Exception)
        {
            return "Installation or cleanup incomplete. Review the .web-update folder and Windows.md before another update.";
        }
    }
}
