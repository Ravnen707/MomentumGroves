using System.Diagnostics;
using MomentumGroves.Models;

namespace MomentumGroves.Service;

internal sealed class WebInstaller
{
    private const string Suffix = ".web-update";
    private const string Worker = "worker";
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
        await worker.StandardInput.WriteLineAsync($"{Environment.ProcessId} {version} {_installedHash} {_candidateHash}");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!File.Exists(Path.Combine(Workspace, "armed")))
        {
            if (worker.HasExited)
            {
                throw new IOException();
            }

            await Task.Delay(100, timeout.Token);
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
            using var parent = Process.GetProcessById(int.Parse(fields[0]));
            var version = Version.Parse(fields[1]);
            if (fields.Length != 4 || version <= RunningVersion() || version.Build != -1 ||
                !string.Equals(parent.MainModule?.FileName, executable, StringComparison.OrdinalIgnoreCase))
            {
                return 1;
            }

            using (Gate(profile))
            {
                File.Open(Path.Combine(workspace, "armed"), FileMode.CreateNew).Dispose();
                if (Console.ReadLine() != "commit" || !parent.WaitForExit(180000) || parent.ExitCode != 0)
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

        Directory.Move(root, previous);
        try
        {
            Directory.Move(candidate, root);
            if (WebDistribution.Verify(root, version) != newHash)
            {
                throw new InvalidDataException();
            }

            using var receipt = File.Open(Path.Combine(workspace, "installed"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            receipt.Write(System.Text.Encoding.ASCII.GetBytes($"{version} {RunningVersion()} {oldHash} {newHash}"));
            receipt.Flush(true);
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
                    break;
                }
                catch (IOException)
                {
                    Thread.Sleep(100);
                }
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
