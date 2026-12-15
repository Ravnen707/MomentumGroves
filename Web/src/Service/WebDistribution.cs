using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MomentumGroves.Service;

internal static class WebDistribution
{
    internal const string Executable = "MomentumGroves.exe";
    private const string Inventory = "distribution.sha256";
    private const string Allowed = @"\A(?:[A-Za-z0-9._-]+\.dll|MomentumGroves\.exe|createdump\.exe|" +
        @"MomentumGroves(?:\.Browser)?\.(?:runtimeconfig|deps|staticwebassets\.endpoints)\.json|src/Data/frida-fiber\.json|" +
        @"wwwroot/(?:js|css|Logo|TrainingImages|nutrition-runtime)/[A-Za-z0-9_./ -]+\.(?:js|css|png|jpe?g|webp|wasm)(?:\.br|\.gz)?|" +
        @"Windows\.md|CreateShortcut\.ps1|version\.json|distribution\.sha256)\z";

    /// <summary>
    /// Extracts regular files exclusively, limiting actual expanded bytes independently of ZIP declarations.
    /// </summary>
    /// <param name="stream">Verified ZIP still held under exclusive access.</param>
    /// <param name="root">New empty staging folder.</param>
    internal static void Extract(Stream stream, string root)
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
            if ((entry.ExternalAttributes & 0x450) != 0 || ((entry.ExternalAttributes >> 16) & 0xf000) is not (0 or 0x8000) ||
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
            using var input = entry.Open();
            int read;
            while ((read = input.Read(buffer)) > 0)
            {
                if (output.Position + read > entry.Length)
                {
                    throw new InvalidDataException();
                }

                output.Write(buffer, 0, read);
            }

            if (output.Length != entry.Length)
            {
                throw new InvalidDataException();
            }

            remaining -= entry.Length;
        }
    }

    /// <summary>
    /// Restricts paths to publish outputs with unambiguous Windows components.
    /// </summary>
    /// <param name="name">Slash-separated relative path.</param>
    /// <returns>Whether every component is safe for extraction.</returns>
    private static bool SafeName(string name)
    {
        return name.Length <= 240 && Regex.IsMatch(name, Allowed, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) &&
            name.Split('/').All(part => part.Length > 0 && !part.EndsWith('.') && part.Trim() == part &&
                !Regex.IsMatch(part, @"\A(?:CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9]) *(?:\.|\z)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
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
    /// <returns>Regular files in the tree.</returns>
    internal static IEnumerable<string> Files(string root)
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
                foreach (var child in Files(path))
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

    /// <summary>
    /// Checks the entire installed tree against the package inventory before moving or retiring it.
    /// </summary>
    /// <param name="root">Application directory, excluding the persistent profile.</param>
    /// <param name="version">Expected numeric product version.</param>
    /// <returns>Inventory fingerprint for verification across process and rename boundaries.</returns>
    internal static string Verify(string root, Version version)
    {
        CheckParents(new DirectoryInfo(root));
        var files = Files(root).Select(path => Path.GetRelativePath(root, path).Replace('\\', '/')).ToHashSet(StringComparer.Ordinal);
        if (!files.Remove(Inventory) || files.Count > 8192 || files.Any(path => !SafeName(path)) ||
            !files.Any(name => name.StartsWith("wwwroot/nutrition-runtime/_framework/MomentumGroves.Browser.", StringComparison.Ordinal) &&
                name.EndsWith(".wasm", StringComparison.Ordinal)))
        {
            throw new InvalidDataException();
        }

        string[] required = [Executable, "MomentumGroves.dll", "MomentumGroves.deps.json", "MomentumGroves.runtimeconfig.json",
            "coreclr.dll", "hostfxr.dll", "hostpolicy.dll", "e_sqlite3.dll", "Microsoft.AspNetCore.Mvc.Razor.dll",
            "MomentumGroves.staticwebassets.endpoints.json", "src/Data/frida-fiber.json", "wwwroot/js/app.js",
            "wwwroot/js/admin/web-update.js", "wwwroot/nutrition-runtime/_framework/dotnet.js", "version.json", "Windows.md", "CreateShortcut.ps1"];
        var inventory = Path.Combine(root, Inventory);
        if (!required.All(files.Contains) || new FileInfo(inventory).Length > 4 * 1024 * 1024)
        {
            throw new InvalidDataException();
        }

        CheckDependencies(root, files);
        foreach (var line in File.ReadLines(inventory))
        {
            if (line.Length < 66 || line[64] != ' ' || !files.Remove(line[65..]) || Hash(Path.Combine(root, line[65..])) != line[..64])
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
            foreach (var group in library.Value.EnumerateObject().Where(property => property.Name is "runtime" or "native"))
            {
                foreach (var asset in group.Value.EnumerateObject())
                {
                    if (asset.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    {
                        libraries.Add(Path.GetFileName(asset.Name));
                    }
                }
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
        if (metadata.GetProperty("application").GetString() != "Web" || metadata.GetProperty("runtime").GetString() != "win-x64" ||
            metadata.GetProperty("version").GetString() != version.ToString() || pe.PEHeaders.CoffHeader.Machine != Machine.Amd64 ||
            resource.OriginalFilename != "MomentumGroves.dll" || resource.ProductVersion?.Split('+')[0] != version.ToString() ||
            assembly.Name != "MomentumGroves" || assembly.Version != new Version(version.Major, version.Minor, 0, 0))
        {
            throw new InvalidDataException();
        }
    }

    /// <summary>
    /// Computes the uppercase SHA-256 used by the publication inventory.
    /// </summary>
    /// <param name="path">Regular file within the distribution.</param>
    /// <returns>The file digest in hexadecimal.</returns>
    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
