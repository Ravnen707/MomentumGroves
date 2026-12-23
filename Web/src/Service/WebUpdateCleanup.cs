using System.Security.Cryptography;

namespace MomentumGroves.Service;

internal static class WebUpdateCleanup
{
    /// <summary>Retries resumable cleanup during transient Windows sharing and process release delays.</summary>
    /// <param name="operation">Idempotent operation with its own validation.</param>
    public static void Retry(Action operation)
    {
        for (var attempt = 0;; attempt++)
        {
            try
            {
                operation();
                return;
            }
            catch (Exception error) when (attempt < 5 && error.HResult is
                                              unchecked((int)0x80070005) or unchecked((int)0x80070020)
                                              or unchecked((int)0x80070021))
            {
                Thread.Sleep(100 << attempt);
            }
        }
    }

    /// <summary>Removes only unmodified files created during the current staging session.</summary>
    /// <param name="workspace">Exclusively reserved workspace.</param>
    /// <param name="staged">Digests captured while writing package and helper files.</param>
    public static void DiscardStage(string workspace, IReadOnlyDictionary<string, string> staged)
    {
        WebDistribution.CheckParents(new DirectoryInfo(workspace));
        var directories = new HashSet<string> { Path.Combine(workspace, "candidate") };
        foreach (var path in staged.Keys)
        {
            for (var parent = Path.GetDirectoryName(path);
                 parent != workspace && parent != null;
                 parent = Path.GetDirectoryName(parent))
            {
                directories.Add(parent);
            }
        }

        var children = new List<string>();
        var files = WebDistribution.Files(workspace, children.Add).ToArray();
        if (children.Any(directory => !directories.Contains(directory)) ||
            files.Any(file => !staged.TryGetValue(file, out var hash) || WebDistribution.Hash(file) != hash))
        {
            throw new InvalidDataException();
        }

        RemoveVerifiedTree(workspace, files, children);
    }

    /// <summary>Resumes cleanup only after startup, acknowledgement and worker release.</summary>
    /// <param name="workspace">Transaction directory validated against the running target.</param>
    /// <param name="fingerprint">Original inventory digest from the installation receipt.</param>
    internal static void Resume(string workspace, string fingerprint)
    {
        WebDistribution.CheckParents(new DirectoryInfo(workspace));
        foreach (var name in new[] { "started", "acknowledged", "retiring" })
        {
            var marker = new FileInfo(Path.Combine(workspace, name));
            if (!marker.Exists || marker.Length != 0 || marker.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new InvalidDataException();
            }
        }

        if (File.Exists(Path.Combine(workspace, "armed")))
        {
            throw new InvalidDataException();
        }

        var worker = Path.Combine(workspace, "worker");
        Retire(Path.Combine(workspace, "previous"), worker, fingerprint);
        Retire(worker, worker, fingerprint);
    }

    /// <summary>Retires an acknowledged copy, keeping the worker inventory until all payload files are gone.</summary>
    /// <param name="root">Fixed previous or worker path within the transaction.</param>
    /// <param name="worker">Worker containing the pinned original inventory.</param>
    /// <param name="fingerprint">Original inventory digest from the installation receipt.</param>
    internal static void Retire(string root, string worker, string fingerprint)
    {
        if (TryRetireEmptyDirectory(root))
        {
            return;
        }

        var (expected, directories) = ReadInventory(root, worker, fingerprint);
        var children = new List<string>();
        var files = WebDistribution.Files(root, children.Add).ToArray();
        foreach (var file in files)
        {
            if (root != worker && file == Path.Combine(root, "desktop.ini"))
            {
                WebDistribution.VerifyDesktopMetadata(file);
                continue;
            }

            if (!expected.TryGetValue(file, out var hash) || WebDistribution.Hash(file) != hash)
            {
                throw new InvalidDataException();
            }
        }

        // Files traversed every directory and rejected reparse points. Never recursively delete unlisted entries.
        if (children.Any(directory => !directories.Contains(directory)))
        {
            throw new InvalidDataException();
        }

        RemoveVerifiedTree(root, files, children, Path.Combine(root, WebDistribution.Inventory));
    }

    /// <summary>Deletes enumerated files and empty parents, retaining the pinned inventory until last.</summary>
    /// <param name="root">Verified directory to remove.</param>
    /// <param name="files">Individual files matched against their digests.</param>
    /// <param name="children">Validated descendants.</param>
    /// <param name="inventory">Optional inventory required to resume recovery cleanup.</param>
    private static void RemoveVerifiedTree(string root, IEnumerable<string> files, IEnumerable<string> children,
        string? inventory = null)
    {
        foreach (var file in files.Where(file => file != inventory))
        {
            DeleteVerifiedFile(file);
        }

        foreach (var directory in children.OrderByDescending(path => path.Length))
        {
            RemoveEmpty(directory);
        }

        if (inventory != null)
        {
            DeleteVerifiedFile(inventory);
        }

        RemoveEmpty(root);
    }

    /// <summary>Clears the read-only attribute only on files already matched to the transaction.</summary>
    /// <param name="path">Verified payload or inventory path.</param>
    private static void DeleteVerifiedFile(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists)
        {
            return;
        }

        if (file.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            throw new InvalidDataException();
        }

        if (file.IsReadOnly)
        {
            file.IsReadOnly = false;
        }

        file.Delete();
    }

    /// <summary>Removes an empty recovery directory after checking its path.</summary>
    /// <param name="root">Recovery directory being retired.</param>
    /// <returns>True if the directory was already absent or has been removed.</returns>
    private static bool TryRetireEmptyDirectory(string root)
    {
        if (!Directory.Exists(root))
        {
            return true;
        }

        WebDistribution.CheckParents(new DirectoryInfo(root));
        if (!Directory.EnumerateFileSystemEntries(root).Any())
        {
            RemoveEmpty(root);
            return true;
        }

        return false;
    }

    /// <summary>Authenticates and parses the worker inventory before any payload is removed.</summary>
    /// <param name="root">Recovery copy whose paths are being checked.</param>
    /// <param name="worker">Worker holding the original manifest.</param>
    /// <param name="fingerprint">Receipt digest for the original manifest.</param>
    /// <returns>Permitted file hashes and their parent directories.</returns>
    private static (Dictionary<string, string> Files, HashSet<string> Directories) ReadInventory(
        string root, string worker, string fingerprint)
    {
        WebDistribution.CheckParents(new DirectoryInfo(worker));
        var reference = new FileInfo(Path.Combine(worker, WebDistribution.Inventory));
        if (!reference.Exists || reference.Length > 4 * 1024 * 1024 ||
            reference.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            throw new InvalidDataException();
        }

        using var stream = reference.OpenRead();
        if (Convert.ToHexString(SHA256.HashData(stream)) != fingerprint)
        {
            throw new InvalidDataException();
        }

        stream.Position = 0;
        var expected = new Dictionary<string, string>(StringComparer.Ordinal);
        var directories = new HashSet<string>(StringComparer.Ordinal);
        using (var reader = new StreamReader(stream))
        {
            while (reader.ReadLine() is { } line)
            {
                if (line.Length < 66 || line[64] != ' ' || !WebDistribution.SafeName(line[65..]))
                {
                    throw new InvalidDataException();
                }

                var path = Path.Combine(root, line[65..].Replace('/', Path.DirectorySeparatorChar));
                expected.Add(path, line[..64]);
                for (var parent = Path.GetDirectoryName(path);
                     parent != root && parent != null;
                     parent = Path.GetDirectoryName(parent))
                {
                    directories.Add(parent);
                }
            }
        }

        var inventory = Path.Combine(root, WebDistribution.Inventory);
        expected.Add(inventory, fingerprint);
        return (expected, directories);
    }

    /// <summary>Clears only the shell read-only bit before removing a known empty directory.</summary>
    /// <param name="path">Verified transaction directory.</param>
    internal static void RemoveEmpty(string path)
    {
        var directory = new DirectoryInfo(path);
        WebDistribution.CheckParents(directory);
        if (directory.Attributes.HasFlag(FileAttributes.ReadOnly))
        {
            directory.Attributes &= ~FileAttributes.ReadOnly;
        }

        directory.Delete();
    }

    /// <summary>Reports only fixed stage names and numeric failure details to the host console.</summary>
    /// <param name="stage">Updater-controlled operation name.</param>
    /// <param name="error">Failure whose message and stack must remain private.</param>
    internal static void Log(string stage, Exception error)
    {
        Console.Error.WriteLine($"Web update {stage} failed ({error.GetType().Name}, 0x{error.HResult:X8}).");
    }
}