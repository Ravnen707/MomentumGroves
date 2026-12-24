using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("MomentumGroves.UnitTests")]

namespace MomentumGroves.Service;

internal static class WebDistribution
{
    internal const string Executable = "MomentumGroves.exe";
    internal const string Inventory = "distribution.sha256";

    /// <summary>Accepts canonical production versions that fit Windows assembly metadata.</summary>
    /// <param name="text">Public version from a tag, receipt or update request.</param>
    /// <param name="version">Parsed numeric identity when valid.</param>
    /// <returns>True for two components or a positive third component.</returns>
    public static bool TryReleaseVersion(string? text, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Version? version)
    {
        return Version.TryParse(text, out version) && version.ToString() == text && version.Revision == -1 &&
               version.Build is not 0 and <= 65534 && version.Major <= 65534 && version.Minor <= 65534 &&
               version != new Version(0, 0);
    }

    /// <summary>Maps assembly build zero back to the original two-component release format.</summary>
    /// <param name="identity">Assembly version from the running or staged executable.</param>
    /// <returns>Public numeric identity including a positive patch when present.</returns>
    public static Version PublicVersion(Version identity)
    {
        return identity.Build > 0 ? new Version(identity.Major, identity.Minor, identity.Build) : new Version(identity.Major, identity.Minor);
    }

    private const string Allowed = @"\A(?:[A-Za-z0-9._-]+\.dll|MomentumGroves\.exe|createdump\.exe|" +
                                   @"MomentumGroves(?:\.Browser)?\.(?:runtimeconfig|deps|staticwebassets\.endpoints)\.json|src/Data/frida-fiber\.json|" +
                                   @"wwwroot/(?:js|css|Logo|TrainingImages|nutrition-runtime)/[A-Za-z0-9_./ -]+\.(?:js|css|png|jpe?g|webp|wasm)(?:\.br|\.gz)?|" +
                                   @"Windows\.md|CreateShortcut\.ps1|version\.json|distribution\.sha256)\z";

    /// <summary>
    /// Extracts regular files exclusively, limiting actual expanded bytes independently of ZIP declarations.
    /// </summary>
    /// <param name="stream">Verified ZIP still held under exclusive access.</param>
    /// <param name="root">New empty staging folder.</param>
    /// <param name="staged">Optional record of files created exclusively by this download.</param>
    internal static void Extract(Stream stream, string root, Dictionary<string, string>? staged = null)
    {
        stream.Position = 0;
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, true);
        if (archive.Entries.Count > 8192)
        {
            throw new InvalidDataException();
        }

        long remaining = 1536L * 1024 * 1024;
        var buffer = new byte[81920];
        foreach (var entry in archive.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            if ((entry.ExternalAttributes & 0x450) != 0 ||
                ((entry.ExternalAttributes >> 16) & 0xf000) is not (0 or 0x8000) ||
                entry.Length > remaining || !SafeName(name))
            {
                throw new InvalidDataException();
            }

            var path = Path.GetFullPath(name, root);
            if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                throw new InvalidDataException();
            }

            var parent = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            CheckParents(parent);
            using var output = File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using var input = entry.Open();
            int read;
            while ((read = input.Read(buffer)) > 0)
            {
                if (output.Position + read > entry.Length)
                {
                    throw new InvalidDataException();
                }

                output.Write(buffer, 0, read);
                digest.AppendData(buffer, 0, read);
            }

            if (output.Length != entry.Length)
            {
                throw new InvalidDataException();
            }

            staged?.Add(path, Convert.ToHexString(digest.GetHashAndReset()));
            remaining -= entry.Length;
        }
    }

    /// <summary>
    /// Restricts paths to publish outputs with unambiguous Windows components.
    /// </summary>
    /// <param name="name">Slash-separated relative path.</param>
    /// <returns>Whether every component is safe for extraction.</returns>
    internal static bool SafeName(string name)
    {
        return name.Length <= 240 &&
               Regex.IsMatch(name, Allowed, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) &&
               name.Split('/').All(part => part.Length > 0 && !part.EndsWith('.') && part.Trim() == part &&
                                           !Regex.IsMatch(part, @"\A(?:CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9]) *(?:\.|\z)",
                                               RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
    }

    /// <summary>
    /// Refuses junctions and symbolic links along the installation or staging path.
    /// </summary>
    /// <param name="directory">Existing directory to inspect through the volume root.</param>
    internal static void CheckParents(DirectoryInfo directory)
    {
        for (var current = directory; current != null; current = current.Parent)
        {
            if (current.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new InvalidDataException();
            }
        }
    }

    /// <summary>
    /// Enumerates a distribution without following any nested reparse point.
    /// </summary>
    /// <param name="root">Directory whose contents are being checked.</param>
    /// <param name="visitDirectory">Optional observer for checked child directories.</param>
    /// <returns>Regular files in the tree.</returns>
    internal static IEnumerable<string> Files(string root, Action<string>? visitDirectory = null)
    {
        foreach (var path in Directory.EnumerateFileSystemEntries(root))
        {
            var attributes = File.GetAttributes(path);
            if (attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new InvalidDataException();
            }

            if (attributes.HasFlag(FileAttributes.Directory))
            {
                visitDirectory?.Invoke(path);
                foreach (var child in Files(path, visitDirectory))
                {
                    yield return child;
                }
            }
            else
            {
                yield return path;
            }
        }
    }

    /// <summary>Excludes only the observed Explorer localization record from the installed tree.</summary>
    /// <param name="root">Installed or previous application directory.</param>
    /// <returns>All distribution files, excluding verified shell metadata.</returns>
    internal static IEnumerable<string> InstalledFiles(string root)
    {
        foreach (var file in Files(root))
        {
            if (file != Path.Combine(root, "desktop.ini"))
            {
                yield return file;
                continue;
            }

            VerifyDesktopMetadata(file);
        }
    }

    /// <summary>Accepts only the bounded hidden system localization record observed on Windows.</summary>
    /// <param name="file">Root desktop.ini checked for redirects during enumeration.</param>
    internal static void VerifyDesktopMetadata(string file)
    {
        const FileAttributes required = FileAttributes.Hidden | FileAttributes.System;
        var info = new FileInfo(file);
        if ((info.Attributes & required) != required || info.Length > 256)
        {
            throw new InvalidDataException("Invalid shell metadata.");
        }

        var bytes = File.ReadAllBytes(file);
        var contents = bytes.AsSpan().StartsWith(new byte[] { 0xff, 0xfe })
            ? System.Text.Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2)
            : System.Text.Encoding.UTF8.GetString(bytes);
        if (!Regex.IsMatch(contents,
                @"\A\uFEFF?\[LocalizedFileNames\]\r?\nMomentumGroves\.exe=@MomentumGroves,0(?:\r?\n)?\z"))
        {
            throw new InvalidDataException("Unexpected shell metadata.");
        }
    }

    /// <summary>
    /// Checks the entire installed tree against the package inventory before moving or retiring it.
    /// </summary>
    /// <param name="root">Application directory, excluding the persistent profile.</param>
    /// <param name="version">Expected numeric product version.</param>
    /// <param name="installed">Allow verified Explorer metadata only for an installed tree.</param>
    /// <returns>Inventory fingerprint for verification across process and rename boundaries.</returns>
    internal static string Verify(string root, Version version, bool installed = false)
    {
        CheckParents(new DirectoryInfo(root));
        var files = (installed ? InstalledFiles(root) : Files(root))
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/')).ToHashSet(StringComparer.Ordinal);
        if (!files.Remove(Inventory) || files.Count > 8192 || files.Any(path => !SafeName(path)) ||
            !files.Any(name =>
                name.StartsWith("wwwroot/nutrition-runtime/_framework/MomentumGroves.Browser.",
                    StringComparison.Ordinal) &&
                name.EndsWith(".wasm", StringComparison.Ordinal)))
        {
            throw new InvalidDataException();
        }

        string[] required =
        [
            Executable, "MomentumGroves.dll", "MomentumGroves.deps.json", "MomentumGroves.runtimeconfig.json",
            "coreclr.dll", "hostfxr.dll", "hostpolicy.dll", "e_sqlite3.dll", "Microsoft.AspNetCore.Mvc.Razor.dll",
            "MomentumGroves.staticwebassets.endpoints.json", "src/Data/frida-fiber.json", "wwwroot/js/app.js",
            "wwwroot/js/admin/web-update.js", "wwwroot/nutrition-runtime/_framework/dotnet.js", "version.json",
            "Windows.md", "CreateShortcut.ps1"
        ];
        var inventory = Path.Combine(root, Inventory);
        if (!required.All(files.Contains) || new FileInfo(inventory).Length > 4 * 1024 * 1024)
        {
            throw new InvalidDataException();
        }

        CheckDependencies(root, files);
        foreach (var line in File.ReadLines(inventory))
        {
            if (line.Length < 66 || line[64] != ' ' || !files.Remove(line[65..]) ||
                Hash(Path.Combine(root, line[65..])) != line[..64])
            {
                throw new InvalidDataException();
            }
        }

        if (files.Count != 0)
        {
            throw new InvalidDataException();
        }

        CheckIdentity(root, version);
        return Hash(inventory);
    }

    /// <summary>
    /// Matches the exact DLL set against the self-contained Windows runtime and managed dependency graph.
    /// </summary>
    /// <param name="root">Package directory containing the SDK dependency manifest.</param>
    /// <param name="files">All package files before inventory reconciliation.</param>
    private static void CheckDependencies(string root, HashSet<string> files)
    {
        using var stream = File.OpenRead(Path.Combine(root, "MomentumGroves.deps.json"));
        using var document = JsonDocument.Parse(stream, new JsonDocumentOptions { AllowDuplicateProperties = false });
        var target = document.RootElement.GetProperty("runtimeTarget").GetProperty("name").GetString();
        if (target is null || !target.EndsWith("/win-x64", StringComparison.Ordinal))
        {
            throw new InvalidDataException();
        }

        var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var library in document.RootElement.GetProperty("targets").GetProperty(target).EnumerateObject())
        {
            foreach (var group in library.Value.EnumerateObject()
                         .Where(property => property.Name is "runtime" or "native"))
            {
                libraries.UnionWith(group.Value.EnumerateObject()
                    .Where(asset => asset.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    .Select(asset => Path.GetFileName(asset.Name)));
            }
        }

        if (!libraries.SetEquals(files.Where(name => name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))))
        {
            throw new InvalidDataException();
        }
    }

    /// <summary>
    /// Validates the apphost architecture and both version resources without loading candidate code.
    /// </summary>
    /// <param name="root">Verified package directory.</param>
    /// <param name="version">Release tag components.</param>
    private static void CheckIdentity(string root, Version version)
    {
        using var stream = File.OpenRead(Path.Combine(root, "version.json"));
        using var json = JsonDocument.Parse(stream,
            new JsonDocumentOptions { AllowDuplicateProperties = false });
        var metadata = json.RootElement;
        var executable = Path.Combine(root, Executable);
        using var pe = new PEReader(File.OpenRead(executable));
        var assembly = AssemblyName.GetAssemblyName(Path.Combine(root, "MomentumGroves.dll"));
        var resource = FileVersionInfo.GetVersionInfo(executable);
        if (metadata.GetProperty("application").GetString() != "Web" ||
            metadata.GetProperty("runtime").GetString() != "win-x64" ||
            metadata.GetProperty("version").GetString() != version.ToString() ||
            pe.PEHeaders.CoffHeader.Machine != Machine.Amd64 ||
            resource.OriginalFilename != "MomentumGroves.dll" ||
            resource.ProductVersion?.Split('+')[0] != version.ToString() ||
            assembly.Name != "MomentumGroves" || assembly.Version != new Version(version.Major, version.Minor, Math.Max(0, version.Build), 0))
        {
            throw new InvalidDataException();
        }
    }

    /// <summary>
    /// Computes the uppercase SHA-256 used by the publication inventory.
    /// </summary>
    /// <param name="path">Regular file within the distribution.</param>
    /// <returns>The file digest in hexadecimal.</returns>
    internal static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
