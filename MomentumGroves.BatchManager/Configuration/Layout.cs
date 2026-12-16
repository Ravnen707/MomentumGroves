using System.IO;
using MomentumGroves.Batch.Configuration;

namespace MomentumGroves.BatchManager.Configuration;

internal static class Layout
{
    internal static string Checkout => FindWorkspace();
    internal static string Automation => Path.Combine(Checkout, "Automation", "Ansible");
    internal static string Logs => Path.Combine(Automation, "practice");
#if DEBUG
    private const string Build = "Debug";
#else
    private const string Build = "Release";
#endif

    /// <summary>
    /// Supports a standalone manager pointing at a trusted automation checkout.
    /// </summary>
    private static string FindWorkspace()
    {
        string? configured = Environment.GetEnvironmentVariable("MG_WORKSPACE");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Automation", "Ansible", "batch.py")))
            {
                return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException();
    }

    /// <summary>
    /// Resolves the job assembly and host without invoking a shell or the Windows PATH.
    /// </summary>
    internal static (string Host, string Dll, string Distribution) Resolve()
    {
        var settings = Store.Load(Checkout);
        string dll = Environment.GetEnvironmentVariable("MG_BATCH_DLL") ??
            Path.Combine(Checkout, "MomentumGroves.Batch", "bin", Build, "net10.0", "MomentumGroves.Batch.dll");
        string user = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet");
        string system = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet");
        string host = settings.Dotnet ?? new[] { user, Environment.GetEnvironmentVariable("DOTNET_ROOT_X64"),
                Environment.GetEnvironmentVariable("DOTNET_ROOT"), system }
            .OfType<string>().Where(path => Path.IsPathFullyQualified(path))
            .Where(path => Directory.Exists(Path.Combine(path, "shared", "Microsoft.NETCore.App")) &&
                Directory.EnumerateDirectories(Path.Combine(path, "shared", "Microsoft.NETCore.App"), "10.*").Any())
            .Select(path => Path.Combine(path, "dotnet.exe")).FirstOrDefault(File.Exists) ?? "";
        if (!Path.IsPathFullyQualified(host) || !File.Exists(host) || !Path.IsPathFullyQualified(dll) ||
            !File.Exists(dll) || string.IsNullOrWhiteSpace(settings.Distribution) ||
            !File.Exists(Path.Combine(Automation, "batch.py")))
        {
            throw new FileNotFoundException();
        }
        return (host, dll, settings.Distribution);
    }
}
