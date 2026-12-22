using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace MomentumGroves.Batch.Configuration;

public sealed record Store(string Root, string Distribution = "Ubuntu", string? Dotnet = null,
    string? ExportRoot = null, string? FridaPath = null, bool MobileDataApiEnabled = false)
{
    internal static readonly string Local = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MomentumGroves");

    /// <summary>
    /// Loads only non-secret host settings from the checkout.
    /// </summary>
    internal static Store Load(string checkout)
    {
        string path = Path.Combine(checkout, "MomentumGroves.Batch", "batch.local.json");
        return File.Exists(path) ? JsonSerializer.Deserialize<Store>(File.ReadAllText(path),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? throw new InvalidDataException() : new Store("");
    }

    /// <summary>
    /// Uses disjoint roots and refuses aliases, network shares and non-NTFS volumes.
    /// </summary>
    internal static string Category(string checkout, bool practice)
    {
        string sandbox = Path.Combine(Local, "Practice");
        string root = practice ? sandbox : Load(checkout).Root;
        if (!Path.IsPathFullyQualified(root) || root.Length < 3 || root[1] != ':' || root[2] is not ('\\' or '/'))
        {
            throw new InvalidDataException();
        }
        string folder = Path.GetFullPath(Path.Combine(root, "Supabase"));
        if (!practice && (Within(folder, sandbox) || Within(sandbox, folder) ||
            Within(folder, Path.Combine(Local, "Registry")) || Within(Local, folder)))
        {
            throw new InvalidDataException();
        }
        return folder;
    }

    /// <summary>
    /// Resolves the configured CSV root and excludes reserved storage before navigation or publication.
    /// </summary>
    internal static string ExportDirectory(string checkout)
    {
        var settings = Load(checkout);
        string path = settings.ExportRoot ?? "";
        if (!OperatingSystem.IsWindows() || !Path.IsPathFullyQualified(path) || path.Length < 4 ||
            path[1] != ':' || path[2] is not ('/' or '\\'))
        {
            throw new InvalidDataException();
        }
        path = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
        var reserved = new List<string> { Local, Path.TrimEndingDirectorySeparator(Path.GetFullPath(checkout)) };
        if (!string.IsNullOrWhiteSpace(settings.Root))
        {
            reserved.Add(Category(checkout, false));
        }
        if (path.Length <= 3 || reserved.Any(p => Within(path, p) || Within(p, path)))
        {
            throw new InvalidDataException();
        }
        return path;
    }

    /// <summary>
    /// Compares full path components including the trailing separator.
    /// </summary>
    internal static bool Within(string child, string parent)
    {
        return (child + "\\").StartsWith(parent + "\\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Separates publication records from the backup directory and from other profiles.
    /// </summary>
    internal static string Registry(string folder, bool practice)
    {
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder.ToUpperInvariant())));
        return Path.Combine(Local, "Registry", practice ? "Practice" : "Live", key);
    }

    /// <summary>
    /// Returns only finalized registry entries with a corresponding snapshot.
    /// </summary>
    internal static IEnumerable<string> History(string folder, bool practice)
    {
        string registry = Registry(folder, practice);
        if (!Directory.Exists(registry))
        {
            return [];
        }
        return Directory.EnumerateFiles(registry, "*.published")
            .Select(Path.GetFileNameWithoutExtension).OfType<string>()
            .Where(name => ValidName(name) && File.Exists(Path.Combine(folder, name)) &&
                !File.GetAttributes(Path.Combine(folder, name)).HasFlag(FileAttributes.ReparsePoint) &&
                !File.GetAttributes(Path.Combine(registry, name + ".published")).HasFlag(FileAttributes.ReparsePoint))
            .OrderDescending(StringComparer.Ordinal).ToArray();
    }

    /// <summary>
    /// Restricts registry references to one batch filename component.
    /// </summary>
    internal static bool ValidName(string name)
    {
        return System.Text.RegularExpressions.Regex.IsMatch(name, @"^mg-[0-9]{21}-[a-f0-9]{32}\.mgbackup\.sqlite\z");
    }
}

/// <summary>
/// Holds ancestor handles without delete sharing for the duration of a filesystem operation.
/// </summary>
internal sealed class DirectoryGuard : IDisposable
{
    private readonly List<SafeFileHandle> handles = [];

    /// <summary>
    /// Opens the directory entry itself without following a reparse point.
    /// </summary>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, FileShare share,
        IntPtr security, FileMode mode, uint flags, IntPtr template);

    /// <summary>
    /// Resolves the DOS path represented by a pinned directory handle.
    /// </summary>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, uint size, uint flags);

    /// <summary>
    /// Checks each parent before creating its child. Rejects junctions, short aliases and SUBST paths.
    /// </summary>
    internal void Pin(string path, bool create = true)
    {
        string root = Path.GetPathRoot(path)!;
        var drive = new DriveInfo(root);
        if (drive.DriveType != DriveType.Fixed || drive.DriveFormat != "NTFS")
        {
            throw new InvalidDataException();
        }
        string current = root;
        foreach (string part in path[root.Length..].Split('\\').Prepend(""))
        {
            current = Path.Combine(current, part);
            if (part.EndsWith('.') || part.EndsWith(' ') || part.Contains(':'))
            {
                throw new InvalidDataException();
            }
            if (!Directory.Exists(current))
            {
                if (!create)
                {
                    return;
                }
                Directory.CreateDirectory(current);
            }
            var handle = CreateFile(current, 0x80, FileShare.ReadWrite, IntPtr.Zero,
                FileMode.Open, 0x02200000, IntPtr.Zero);
            handles.Add(handle);
            var physical = new StringBuilder(32768);
            if (handle.IsInvalid || File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint) ||
                GetFinalPathNameByHandle(handle, physical, (uint)physical.Capacity, 0) == 0 ||
                !string.Equals(physical.ToString(), @"\\?\" + current, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException();
            }
        }
    }

    /// <summary>
    /// Checks effective directory access using OPEN_EXISTING only. For a first backup,
    /// check the closest existing parent for permission to create the missing path.
    /// </summary>
    internal void CheckAccess(string path, bool requireExisting, bool writable, bool subdirectories = false)
    {
        const uint list = 1, addFile = 2, addDirectory = 4;
        Pin(path, false);
        string current = path;
        while (!Directory.Exists(current))
        {
            string component = Path.GetFileName(current);
            if (component.EndsWith('.') || component.EndsWith(' ') || component.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                throw new InvalidDataException();
            }
            if (requireExisting)
            {
                throw new DirectoryNotFoundException();
            }
            try
            {
                _ = File.GetAttributes(current);
                throw new InvalidDataException();
            }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
            {
                current = Path.GetDirectoryName(current) ?? throw new InvalidDataException();
            }
        }
        uint access = current != path ? addDirectory : list;
        if (writable && current == path)
        {
            access |= addFile;
            if (subdirectories)
            {
                access |= addDirectory;
            }
        }
        using var handle = CreateFile(current, access, FileShare.ReadWrite, IntPtr.Zero,
            FileMode.Open, 0x02200000, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            throw new UnauthorizedAccessException();
        }
    }

    /// <summary>
    /// Releases the pinned components after the final file operation.
    /// </summary>
    public void Dispose()
    {
        foreach (var handle in handles)
        {
            handle.Dispose();
        }
    }
}
