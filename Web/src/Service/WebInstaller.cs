using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using MomentumGroves.Configuration;
using MomentumGroves.Models;

namespace MomentumGroves.Service;

internal sealed class WebInstaller
{
    private const string Suffix = ".web-update";
    private const string RecoverySuffix = ".web-recovery";
    private const string Worker = "worker";
    private const string ReceiptName = "receipt";
    private const int MaxReceiptBytes = 2 * 17 + 2 * 64 + 3; // Two 65534.65534.65534 versions, two hashes and spaces.
    private const string LegacyReceiptName = "installed";
    private const string ArmedName = "armed";
    private const string AcknowledgedName = "acknowledged";
    private const string StartedName = "started";
    private const string RetiringName = "retiring";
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
    private readonly Dictionary<string, string> _staged = new(StringComparer.Ordinal);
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
    /// <returns>The running public version including any positive patch.</returns>
    internal static Version RunningVersion()
    {
        var version = typeof(WebInstaller).Assembly.GetName().Version!;
        return WebDistribution.PublicVersion(version);
    }

    /// <summary>
    /// Rejects overlapping storage and reserves an empty sibling directory without merging existing data.
    /// </summary>
    /// <param name="profile">Persistent content root held by the host.</param>
    /// <returns>An exclusive temporary archive removed on close.</returns>
    internal FileStream Begin(string profile)
    {
        CheckLocation(_root, profile);
        _installedHash = WebDistribution.Verify(_root, RunningVersion(), installed: true);
        if (!CreateDirectoryW(Workspace, IntPtr.Zero))
        {
            throw new IOException("Cannot reserve update workspace.", Marshal.GetHRForLastWin32Error());
        }

        _staged.Clear();
        _ownsStage = true;
        if (!CreateDirectoryW(Candidate, IntPtr.Zero))
        {
            _ownsStage = false;
            throw new IOException("Cannot reserve candidate.", Marshal.GetHRForLastWin32Error());
        }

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
        if (app.StartsWith(data, StringComparison.OrdinalIgnoreCase) ||
            data.StartsWith(app, StringComparison.OrdinalIgnoreCase) ||
            data.StartsWith(root + Suffix + "\\", StringComparison.OrdinalIgnoreCase) ||
            data.StartsWith(root + RecoverySuffix + "\\", StringComparison.OrdinalIgnoreCase) ||
            root.StartsWith(@"\\", StringComparison.Ordinal))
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
        if (WebDistribution.Verify(_root, RunningVersion(), installed: true) != _installedHash)
        {
            throw new InvalidDataException();
        }

        if (!CreateDirectoryW(Helper, IntPtr.Zero))
        {
            throw new IOException("Cannot reserve worker.", Marshal.GetHRForLastWin32Error());
        }

        foreach (var file in WebDistribution.InstalledFiles(_root))
        {
            var destination = Path.Combine(Helper, Path.GetRelativePath(_root, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            WebDistribution.CheckParents(Directory.GetParent(destination)!);
            var fingerprint = WebDistribution.Hash(file);
            File.Copy(file, destination);
            _staged.Add(destination, fingerprint);
            var copy = new FileInfo(destination);
            if (copy.IsReadOnly)
            {
                copy.IsReadOnly = false;
            }
        }

        if (WebDistribution.Verify(Helper, RunningVersion()) != _installedHash)
        {
            throw new InvalidDataException();
        }
    }

    /// <summary>Tracks extracted content so cancellation never recursively deletes an untrusted tree.</summary>
    /// <param name="archive">Verified package owned by the active download.</param>
    internal void Extract(Stream archive)
    {
        WebDistribution.Extract(archive, Candidate, _staged);
    }

    /// <summary>
    /// Removes only the staging tree created by this host before handoff.
    /// </summary>
    internal void Discard()
    {
        if (_ownsStage)
        {
            WebUpdateCleanup.DiscardStage(Workspace, _staged);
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

        ValidateBeforeLaunch(Workspace, "candidate", null, false);
        using var worker = Process.Start(_start) ?? throw new IOException();
        using var host = Process.GetCurrentProcess();
        if (!DuplicateHandle(host.SafeHandle, host.SafeHandle, worker.SafeHandle, out var remoteHandle,
                Synchronize | QueryLimitedInformation, false, 0))
        {
            worker.StandardInput.Close();
            throw new IOException();
        }

        await worker.StandardInput.WriteLineAsync(
            $"{remoteHandle.ToInt64()} {version} {_installedHash} {_candidateHash}");
        using var timeout = new CancellationTokenSource(HandshakeTimeout);
        while (!File.Exists(Path.Combine(Workspace, ArmedName)))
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

        _ownsStage = false;
        _staged.Clear();
        await worker.StandardInput.WriteLineAsync("commit");
    }

    /// <summary>
    /// Acquires the cross-process update gate also checked when a normal desktop instance starts.
    /// </summary>
    /// <param name="profile">Private user profile.</param>
    /// <returns>The exclusive gate handle.</returns>
    internal static FileStream Gate(string profile)
    {
        return File.Open(Path.Combine(profile, "web-update.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite,
            FileShare.None);
    }

    /// <summary>
    /// Runs only from the fixed sibling worker location and requires a live matching host and private stdin handoff.
    /// </summary>
    /// <returns>Zero after launching the verified replacement, otherwise a recovery exit code.</returns>
    internal static int Apply()
    {
        var helper = new DirectoryInfo(AppContext.BaseDirectory);
        var workspace = helper.Parent?.FullName;
        if (!Console.IsInputRedirected || helper.Name != Worker || workspace is null ||
            !workspace.EndsWith(Suffix, StringComparison.Ordinal))
        {
            return 1;
        }

        var root = workspace[..^Suffix.Length];
        var executable = Path.Combine(root, WebDistribution.Executable);
        var failure = "Installation failed before replacement. Reopen MomentumGroves and see Windows.md.";
        var stage = "worker handoff";
        try
        {
            var profile = WindowsHost.GetProfilePath();
            CheckLocation(root, profile);
            WebDistribution.CheckParents(helper);
            var fields = Console.ReadLine()!.Split(' ');
            using var parent = new SafeProcessHandle(new IntPtr(long.Parse(fields[0])), ownsHandle: true);
            if (fields.Length != 4 || !WebDistribution.TryReleaseVersion(fields[1], out var version) || version <= RunningVersion() ||
                !IsRunningParent(parent, executable))
            {
                return 1;
            }

            using (Gate(profile))
            {
                if (!AwaitCommit(workspace, parent))
                {
                    return 1;
                }

                using var instance = File.Open(Path.Combine(profile, "instance.lock"), FileMode.Open,
                    FileAccess.ReadWrite, FileShare.None);
                failure =
                    "Replacement failed. Check the original folder and .web-update\\previous before reopening. See Windows.md.";
                Replace(root, workspace, version, fields[2], fields[3], ref stage);
            }

            failure = "Installed files verified but launch failed. Open MomentumGroves.exe manually. See Windows.md.";
            stage = "replacement launch";
            using var child = Process.Start(new ProcessStartInfo(executable)
                                  { WorkingDirectory = root, UseShellExecute = false })
                              ?? throw new IOException();
            failure =
                "Startup failed or is still pending. Keep the previous files and check database compatibility. See Windows.md.";
            stage = "startup acknowledgement";
            if (AcknowledgeStartup(workspace, child))
            {
                return 0;
            }
        }
        catch (Exception error)
        {
            WebUpdateCleanup.Log(stage, error);
            failure += $"\nStage: {stage} ({error.GetType().Name}, 0x{error.HResult:X8}).";
        }

        Console.Error.WriteLine(failure);
        if (OperatingSystem.IsWindows())
        {
            ShowFailure(IntPtr.Zero, failure, "MomentumGroves Web update", 0x10);
        }

        return 1;
    }

    /// <summary>
    /// Confirms the inherited handle belongs to the expected running installation.
    /// </summary>
    /// <param name="parent">Inherited process handle.</param>
    /// <param name="executable">Expected absolute image path.</param>
    /// <returns>Whether the parent is still running the expected image.</returns>
    private static bool IsRunningParent(SafeProcessHandle parent, string executable)
    {
            var image = new StringBuilder(32768);
            var length = image.Capacity;
        return !parent.IsInvalid && QueryFullProcessImageNameW(parent, 0, image, ref length) &&
               string.Equals(image.ToString(), executable, StringComparison.OrdinalIgnoreCase) &&
               WaitForSingleObject(parent, 0) == WaitTimeout;
    }

    /// <summary>
    /// Arms the gate and requires explicit commit followed by a clean parent exit.
    /// </summary>
    /// <param name="workspace">Reserved update directory.</param>
    /// <param name="parent">Inherited process handle.</param>
    /// <returns>False when the handshake timed out.</returns>
    /// <exception cref="IOException">Commit or parent shutdown failed.</exception>
    private static bool AwaitCommit(string workspace, SafeProcessHandle parent)
    {
        File.Open(Path.Combine(workspace, ArmedName), FileMode.CreateNew).Dispose();
        // Redirected console reads can block synchronously. Only the worker's main thread can authorize replacement.
        var commit = Task.Run(Console.ReadLine);
        if (!commit.Wait(HandshakeTimeout))
        {
            return false;
        }

        if (commit.Result != "commit" || WaitForSingleObject(parent, 180000) != 0 ||
            !GetExitCodeProcess(parent, out var exitCode) || exitCode != 0)
        {
            throw new IOException();
        }
        return true;
    }

    /// <summary>
    /// Acknowledges the startup signal only while the replacement process is alive.
    /// </summary>
    /// <param name="workspace">Reserved update directory.</param>
    /// <param name="child">Newly launched process.</param>
    /// <returns>Whether the startup signal was accepted.</returns>
    private static bool AcknowledgeStartup(string workspace, Process child)
    {
        for (var attempt = 0; attempt < 1200; attempt++)
        {
            var signal = new FileInfo(Path.Combine(workspace, StartedName));
            if (signal.Exists && signal.Length == 0 && !signal.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                !child.HasExited)
            {
                File.Open(Path.Combine(workspace, AcknowledgedName), FileMode.CreateNew).Dispose();
                return true;
            }

            if (child.WaitForExit(100))
            {
                break;
            }
        }
        return false;
    }

    /// <summary>Reserves the exact sibling without merging a collision or leaving temporary siblings.</summary>
    /// <param name="path">Absolute workspace path.</param>
    /// <param name="security">Null to inherit directory permissions.</param>
    /// <returns>True only for a newly created directory.</returns>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CreateDirectoryW(string path, IntPtr security);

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
    private static extern bool DuplicateHandle(SafeProcessHandle source, SafeProcessHandle handle,
        SafeProcessHandle target,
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
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags, StringBuilder image,
        ref int length);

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
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool MoveFileExW(string source, string destination, uint flags);

    /// <summary>
    /// Shows a local recovery diagnostic even when the previous host console has closed.
    /// </summary>
    /// <param name="owner">Optional parent window.</param>
    /// <param name="text">Sanitized recovery instructions.</param>
    /// <param name="caption">Window title.</param>
    /// <param name="style">Windows error dialog flags.</param>
    /// <returns>The selected dialog button.</returns>
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "MessageBoxW",
        CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int ShowFailure(IntPtr owner, string text, string caption, uint style);

    /// <summary>Retries transient Windows rename failures without overwriting an existing destination.</summary>
    /// <param name="source">Directory being moved within the transaction.</param>
    /// <param name="destination">Unused path on the same volume.</param>
    private static void MoveDirectory(string source, string destination)
    {
        const int accessDenied = unchecked((int)0x80070005);
        const int sharingViolation = unchecked((int)0x80070020);
        const int lockViolation = unchecked((int)0x80070021);
        const int retryLimit = 20;
        for (var attempt = 0;; attempt++)
        {
            WebDistribution.CheckParents(new DirectoryInfo(source));
            WebDistribution.CheckParents(Directory.GetParent(destination)!);
            try
            {
                Directory.Move(source, destination);
                return;
            }
            catch (Exception error) when (attempt < retryLimit &&
                                          error.HResult is accessDenied or sharingViolation or lockViolation)
            {
                Thread.Sleep(250);
            }
        }
    }

    /// <summary>Swaps verified distributions and attempts restoration only before a new host can run.</summary>
    /// <param name="root">Original stable application path.</param>
    /// <param name="workspace">Fixed transaction sibling.</param>
    /// <param name="version">Approved release version.</param>
    /// <param name="oldHash">Original inventory fingerprint.</param>
    /// <param name="newHash">Staged inventory fingerprint.</param>
    /// <param name="stage">Fixed diagnostic step exposed on failure without disclosing paths.</param>
    private static void Replace(string root, string workspace, Version version, string oldHash, string newHash,
        ref string stage)
    {
        var previous = Path.Combine(workspace, "previous");
        var candidate = Path.Combine(workspace, "candidate");
        stage = "distribution verification";
        if (WebDistribution.Verify(root, RunningVersion(), installed: true) != oldHash ||
            WebDistribution.Verify(candidate, version) != newHash)
        {
            throw new InvalidDataException();
        }

        // A receipt pins both inventories before the swap. It never signals successful installation.
        stage = "receipt publication";
        ValidateBeforeLaunch(workspace, "candidate", null);
        var pending = Path.Combine(workspace, "pending");
        using (var receipt = File.Open(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            receipt.Write(Encoding.ASCII.GetBytes($"{version} {RunningVersion()} {oldHash} {newHash}"));
            receipt.Flush(true);
        }

        if (!MoveFileExW(pending, Path.Combine(workspace, ReceiptName), MoveWriteThrough))
        {
            throw new IOException("Cannot publish update receipt.", Marshal.GetHRForLastWin32Error());
        }

        stage = "move original to previous";
        MoveDirectory(root, previous);
        var promoted = false;
        try
        {
            stage = "move candidate to installation";
            MoveDirectory(candidate, root);
            promoted = true;
            stage = "installed distribution verification";
            if (WebDistribution.Verify(root, version) != newHash)
            {
                throw new InvalidDataException();
            }

            stage = "pre-launch marker validation";
            ValidateBeforeLaunch(workspace, "previous", ReceiptName);
        }
        catch
        {
            var failedStage = stage;
            if (promoted)
            {
                stage = "return rejected installation to candidate";
                MoveDirectory(root, candidate);
            }

            stage = "restore previous installation";
            MoveDirectory(previous, root);
            stage = failedStage;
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
            var hasReceipt = File.Exists(Path.Combine(Workspace, ReceiptName)) ||
                             File.Exists(Path.Combine(Workspace, LegacyReceiptName));
            if (Directory.Exists(Previous) || File.Exists(Path.Combine(Workspace, RetiringName)) ||
                File.Exists(Path.Combine(Workspace, AcknowledgedName)) || !Directory.Exists(Candidate) && hasReceipt)
            {
                try
                {
                    ReadReceipt(ReceiptPath(Workspace));
                }
                catch (Exception error)
                {
                    WebUpdateCleanup.Log("startup validation", error);
                    throw;
                }
            }
        }
    }

    /// <summary>Requires one unambiguous receipt, including workspaces published by older workers.</summary>
    /// <param name="workspace">Transaction directory.</param>
    /// <returns>The only published receipt path.</returns>
    public static string ReceiptPath(string workspace)
    {
        var current = Path.Combine(workspace, ReceiptName);
        var legacy = Path.Combine(workspace, LegacyReceiptName);
        var hasCurrent = File.Exists(current);
        if (hasCurrent == File.Exists(legacy))
        {
            throw new InvalidDataException();
        }

        return hasCurrent ? current : legacy;
    }

    /// <summary>Validates the target against a bounded, regular transaction receipt.</summary>
    /// <param name="path">Published receipt selected for this transaction.</param>
    /// <returns>Prior release and pinned inventory digest.</returns>
    private (Version Old, string Hash) ReadReceipt(string path)
    {
        var receipt = new FileInfo(path);
        if (!receipt.Exists || receipt.Length > MaxReceiptBytes || receipt.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            throw new InvalidDataException();
        }

        var fields = File.ReadAllText(receipt.FullName).Split(' ');
        if (fields.Length != 4 || fields[0] != RunningVersion().ToString() ||
            !WebDistribution.TryReleaseVersion(fields[1], out var old) || old >= RunningVersion() ||
            fields[2].Length != 64 || !fields[2].All(Uri.IsHexDigit) ||
            WebDistribution.Verify(_root, RunningVersion(), installed: true) != fields[3])
        {
            throw new InvalidDataException();
        }

        return (old, fields[2]);
    }

    /// <summary>Rejects unexpected transaction entries before any cleanup or signalling.</summary>
    /// <param name="workspace">Promoted transaction directory.</param>
    public static void ValidateWorkspace(string workspace)
    {
        var entries = ReadWorkspaceEntries(workspace);
        ValidateRetirement(entries);
    }

    /// <summary>
    /// Checks the workspace inventory and rejects unknown entries, links and nonempty signals.
    /// </summary>
    /// <param name="workspace">Reserved update directory.</param>
    /// <returns>Recognized directory and file names.</returns>
    /// <exception cref="InvalidDataException">The workspace is inconsistent.</exception>
    private static HashSet<string> ReadWorkspaceEntries(string workspace)
    {
        var entries = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in new DirectoryInfo(workspace).EnumerateFileSystemInfos())
        {
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new InvalidDataException();
            }

            var valid = entry switch
            {
                DirectoryInfo => entry.Name is "previous" or Worker,
                FileInfo { Name: ReceiptName or LegacyReceiptName } => true,
                FileInfo { Length: 0 } => entry.Name is ArmedName or StartedName or AcknowledgedName or RetiringName,
                _ => false
            };
            if (!valid)
            {
                throw new InvalidDataException();
            }

            entries.Add(entry.Name);
        }

        return entries;
    }

    /// <summary>
    /// Checks the receipt and allowed retirement states before any cleanup.
    /// </summary>
    /// <param name="entries">Validated inventory names.</param>
    /// <exception cref="InvalidDataException">The workspace is inconsistent.</exception>
    private static void ValidateRetirement(HashSet<string> entries)
    {
        var armed = entries.Contains(ArmedName);
        var retiring = entries.Contains(RetiringName);
        var started = entries.Contains(StartedName);
        var acknowledged = entries.Contains(AcknowledgedName);
        var worker = entries.Contains(Worker);
        var previous = entries.Contains("previous");
        if (entries.Contains(ReceiptName) == entries.Contains(LegacyReceiptName) || acknowledged && !started ||
            armed && retiring)
        {
            throw new InvalidDataException();
        }

        if (previous || worker)
        {
            // Legacy acknowledged hosts may already have removed previous. Retirement removes worker last.
            var legacyCleanup = entries.Contains(LegacyReceiptName) && acknowledged;
            var awaitingRetirement = armed && (previous || legacyCleanup);
            if (!worker || !(awaitingRetirement || retiring && acknowledged))
            {
                throw new InvalidDataException();
            }
        }
        else if (armed || started && !retiring)
        {
            // Once both copies are gone, cleanup removes acknowledged, started, retiring and finally the receipt.
            throw new InvalidDataException();
        }
    }

    /// <summary>Verifies the old copies before signalling startup, respecting a prior acknowledgement.</summary>
    /// <param name="old">Previous release version.</param>
    /// <param name="hash">Pinned inventory fingerprint.</param>
    /// <param name="legacy">Whether an older worker may have begun cleanup without a retirement checkpoint.</param>
    private void ConfirmStartup(Version old, string hash, bool legacy)
    {
        var armed = Path.Combine(Workspace, ArmedName);
        var acknowledged = Path.Combine(Workspace, AcknowledgedName);
        var started = Path.Combine(Workspace, StartedName);
        // Older hosts may already have removed part of previous after acknowledgement.
        if (!File.Exists(armed) || WebDistribution.Verify(Helper, old) != hash)
        {
            throw new InvalidDataException();
        }

        var hasAcknowledgement = File.Exists(acknowledged);
        if ((!legacy || !hasAcknowledgement) && WebDistribution.Verify(Previous, old, installed: true) != hash)
        {
            throw new InvalidDataException();
        }

        if (!hasAcknowledgement)
        {
            File.Open(started, FileMode.OpenOrCreate).Dispose();
        }
    }

    /// <summary>Rejects stale startup signals and unexpected entries before publication, launch or failed staging preservation.</summary>
    /// <param name="workspace">Transaction directory.</param>
    /// <param name="copy">Expected candidate or previous directory.</param>
    /// <param name="receiptName">Published receipt name, or null before publication.</param>
    /// <param name="armed">Whether the worker has acquired its gate.</param>
    public static void ValidateBeforeLaunch(string workspace, string copy, string? receiptName, bool armed = true)
    {
        var expected = new HashSet<string>(StringComparer.Ordinal) { Worker, copy };
        if (armed)
        {
            expected.Add(ArmedName);
        }

        if (receiptName != null)
        {
            expected.Add(receiptName);
        }

        foreach (var entry in new DirectoryInfo(workspace).EnumerateFileSystemInfos())
        {
            if (!expected.Remove(entry.Name) || entry.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                (entry.Name == Worker || entry.Name == copy) && entry is not DirectoryInfo ||
                entry.Name == ArmedName && entry is not FileInfo { Length: 0 } ||
                entry.Name == receiptName && entry is not FileInfo { Length: <= MaxReceiptBytes })
            {
                throw new InvalidDataException();
            }
        }

        if (expected.Count != 0)
        {
            throw new InvalidDataException();
        }
    }

    /// <summary>Archives complete staging only when both the worker and the running original agree.</summary>
    private void PreserveFailedUpdate()
    {
        var running = RunningVersion();
        var original = WebDistribution.Verify(_root, running, installed: true);
        if (WebDistribution.Verify(Helper, running) != original)
        {
            throw new InvalidDataException();
        }

        var published = File.Exists(Path.Combine(Workspace, ReceiptName)) ||
                        File.Exists(Path.Combine(Workspace, LegacyReceiptName));
        var pending = File.Exists(Path.Combine(Workspace, "pending"));
        if (published || pending)
        {
            var path = published ? ReceiptPath(Workspace) : Path.Combine(Workspace, "pending");
            ValidateBeforeLaunch(Workspace, "candidate", Path.GetFileName(path));
            var fields = File.ReadAllText(path).Split(' ');
            if (fields.Length != 4 || fields[1] != running.ToString() || !WebDistribution.TryReleaseVersion(fields[0], out var target) ||
                target <= running || original != fields[2] ||
                WebDistribution.Verify(Candidate, target) != fields[3])
            {
                throw new InvalidDataException();
            }
        }
        else
        {
            // Death before receipt publication cannot authorize promotion or deletion.
            ValidateBeforeLaunch(Workspace, "candidate", null, File.Exists(Path.Combine(Workspace, ArmedName)));
            WebDistribution.CheckParents(new DirectoryInfo(Candidate));
            var assembly = new FileInfo(Path.Combine(Candidate, "MomentumGroves.dll"));
            if (assembly.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new InvalidDataException();
            }

            var identity = System.Reflection.AssemblyName.GetAssemblyName(assembly.FullName).Version!;
            var target = WebDistribution.PublicVersion(identity);
            if (target <= running)
            {
                throw new InvalidDataException();
            }

            WebDistribution.Verify(Candidate, target);
        }

        WebUpdateCleanup.Retry(CheckWorkerReleased);
        // Keep recoverable failures together and retain the startup guard on every archived copy.
        var recovery = new DirectoryInfo(_root + RecoverySuffix);
        if (!CreateDirectoryW(recovery.FullName, IntPtr.Zero))
        {
            WebDistribution.CheckParents(recovery);
            if (!recovery.Exists || recovery.EnumerateFileSystemInfos().Any(entry =>
                    entry is not DirectoryInfo || entry.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                    !entry.Name.EndsWith(Suffix, StringComparison.Ordinal) ||
                    !Guid.TryParseExact(entry.Name[..^Suffix.Length], "N", out _)))
            {
                throw new InvalidDataException();
            }
        }

        MoveDirectory(Workspace, Path.Combine(recovery.FullName, Guid.NewGuid().ToString("N") + Suffix));
    }

    /// <summary>Preserves verified failed staging or resumes acknowledged cleanup after a successful update.</summary>
    /// <returns>Installation message and its display severity.</returns>
    internal (string? Message, string? Severity) Finish()
    {
        if (!Directory.Exists(Workspace))
        {
            return (null, null);
        }

        var stage = "receipt validation";
        var verified = false;
        try
        {
            WebDistribution.CheckParents(new DirectoryInfo(Workspace));
            if (Directory.Exists(Candidate) && !Directory.Exists(Previous))
            {
                stage = "failed update preservation";
                PreserveFailedUpdate();
                return (
                    $"Web {RunningVersion()} is unchanged. The failed update was preserved. Check for updates to retry.",
                    "info");
            }

            var receipt = ReceiptPath(Workspace);
            var (old, hash) = ReadReceipt(receipt);
            verified = true;
            ValidateWorkspace(Workspace);
            stage = "cleanup validation";
            var started = Path.Combine(Workspace, StartedName);
            var acknowledged = Path.Combine(Workspace, AcknowledgedName);
            var armed = Path.Combine(Workspace, ArmedName);
            var retiring = Path.Combine(Workspace, RetiringName);

            if (Directory.Exists(Previous) || Directory.Exists(Helper) || File.Exists(armed))
            {
                if (!File.Exists(retiring))
                {
                    WebUpdateCleanup.Retry(() =>
                        ConfirmStartup(old, hash, Path.GetFileName(receipt) == LegacyReceiptName));
                    stage = "worker acknowledgement";
                    WaitForWorker(started, acknowledged);
                    ValidateWorkspace(Workspace);
                    WebUpdateCleanup.Retry(() => File.Move(armed, retiring));
                }

                stage = "recovery copy cleanup";
                WebUpdateCleanup.Retry(() => WebUpdateCleanup.Resume(Workspace, hash));
            }

            stage = "receipt cleanup";
            foreach (var marker in new[] { acknowledged, started, retiring, receipt })
            {
                WebUpdateCleanup.Retry(() => File.Delete(marker));
            }

            WebUpdateCleanup.Retry(() => WebUpdateCleanup.RemoveEmpty(Workspace));
            return ($"Web {RunningVersion()} installed successfully.", "success");
        }
        catch (Exception error)
        {
            WebUpdateCleanup.Log(stage, error);
            return verified
                ? (
                    $"Web {RunningVersion()} installed. Cleanup pending. Restart Web or see Windows.md before updating again.",
                    "warning")
                : ("Installation unconfirmed. Preserve .web-update and review Windows.md before updating again.",
                    "error");
        }
    }

    /// <summary>Probes exclusive worker access and releases the handle before moving or retiring its directory.</summary>
    private void CheckWorkerReleased()
    {
        using var access = File.Open(Path.Combine(Helper, WebDistribution.Executable), FileMode.Open,
            FileAccess.ReadWrite, FileShare.None);
    }

    /// <summary>Requires the worker handshake and exclusive access before retiring either copy.</summary>
    /// <param name="started">Host startup signal.</param>
    /// <param name="acknowledged">Worker response.</param>
    private void WaitForWorker(string started, string acknowledged)
    {
        if (!File.Exists(started))
        {
            throw new InvalidDataException();
        }

        for (var attempt = 0; attempt < 50; attempt++)
        {
            if (File.Exists(acknowledged))
            {
                try
                {
                    CheckWorkerReleased();
                    return;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // The worker may still be releasing its executable.
                }
            }

            Thread.Sleep(100);
        }

        throw new TimeoutException();
    }
}
