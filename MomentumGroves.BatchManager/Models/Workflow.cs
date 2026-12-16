using System.Globalization;
using System.IO;

namespace MomentumGroves.BatchManager.Models;

internal sealed record Workflow(string Category, string Name, string Description, string Profile,
    bool HasFolder, bool CanValidate, string[] Stages)
{
    public bool IsLive => Profile == "live";
    public string EnvironmentName => IsLive ? "Live" : "Practice";

    private static readonly string[] BackupStages = ["preflight", "connect", "create", "validate", "publish", "report"];
    internal static readonly string[] ValidationStages = ["preflight", "history", "report"];
    internal static readonly Workflow[] Catalog =
    [
        new("Backup", "Supabase backup", "Live application data", "live", true, true, BackupStages),
        new("Backup", "Practice backup", "Synthetic data", "practice", true, true, BackupStages),
        new("Backup", "Validation failure", "Practice failure simulation", "fault", false, false, BackupStages)
    ];
}

internal sealed record BackupItem(string Filename, string Generation, DateTimeOffset? PublishedUtc, long Bytes)
{
    public string Published => PublishedUtc?.ToLocalTime().ToString("g") ?? "Unknown date";
    public string Size => Bytes >= 1048576 ? $"{Bytes / 1048576d:N1} MB" : $"{Bytes / 1024d:N1} KB";

    /// <summary>
    /// Reads the UTC publication timestamp from the registered name without opening SQLite.
    /// </summary>
    internal static BackupItem Describe(string folder, string filename, int index)
    {
        bool parsed = DateTimeOffset.TryParseExact(filename.Substring(3, 21), "yyyyMMddHHmmssfffffff",
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var stamp);
        string label = index switch { 0 => "Latest", 1 => "Previous", _ => "Older" };
        return new BackupItem(filename, label, parsed ? stamp : null, new FileInfo(Path.Combine(folder, filename)).Length);
    }
}
