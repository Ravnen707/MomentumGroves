using System.Globalization;
using System.IO;

namespace MomentumGroves.BatchManager.Models;

internal sealed record Workflow(string Category, string Name, string Description, string Profile,
    bool HasFolder, bool CanCheckIntegrity, string[] Stages)
{
    public bool IsRestore => Stages == RestoreStages;
    public string ButtonLabel => IsRestore ? "Select" : "Run";
    private static readonly string[] RestoreStages = ["restore-connect", "select", "restore", "report"];
    public bool IsLive => Profile == "live";
    public bool IsPractice => Profile is "practice" or "fault";
    public string EnvironmentName => IsPractice ? "Practice" : IsLive ? "Live" : Profile;

    private static readonly string[] BackupStages = ["preflight", "connect", "create", "validate", "publish", "report"];
    internal static readonly string[] ProbeStages = ["probe-paths", "probe-source", "report"];
    internal static readonly string[] RestoreProbeStages = ["probe-input", "report"];
    internal static readonly string[] IntegrityStages = ["preflight", "history", "report"];

    /// <summary>
    /// Requires matching controller and stage results for both current and archived runs.
    /// Older verification journals used publication preflight before selection.
    /// </summary>
    internal static bool Succeeded(IReadOnlyList<Entry> events)
    {
        if (events.Count == 0 || events[^1] is not { Job: "controller", State: "Successful", Code: 0, Ended: not null })
        {
            return false;
        }
        var stages = events.Where(e => e.Job != "controller" && e.State != "Running").ToArray();
        string[] plan = events[0].Detail switch
        {
            "restore" when stages.FirstOrDefault()?.Job == "preflight" => ["preflight", "select", "restore", "report"],
            "restore" => RestoreStages,
            "probe" => ProbeStages,
            "probe-restore" => RestoreProbeStages,
            "check" => IntegrityStages,
            "backup" => BackupStages,
            _ => stages.Any(e => e.Job == "history") ? IntegrityStages : BackupStages
        };
        return stages.Select(e => e.Job).SequenceEqual(plan) &&
               stages.All(e => e is { State: "Successful", Code: 0, Ended: not null });
    }

    // Append registrations here. Stable ordering preserves registration order within each environment.
    private static readonly Workflow[] Registrations =
    [
        new("Backup", "Supabase backup", "Live application data", "live", true, true, BackupStages),
        new("Backup", "Practice backup", "Synthetic data", "practice", true, true, BackupStages),
        new("Backup", "Validation failure", "Practice failure simulation", "fault", false, false, BackupStages),
        new("Verification", "Backup Restore Verification", "Practice snapshot in private memory", "practice", true, false, RestoreStages),
        new("Verification", "Backup Restore Verification", "Saved live snapshot in private memory", "live", true, false, RestoreStages)
    ];

    internal static readonly Workflow[] Catalog = Registrations
        .GroupBy(workflow => workflow.IsPractice ? "practice" : workflow.Profile)
        .SelectMany(group => group).ToArray();
}

internal sealed record WorkflowPage(int Number, bool IsCurrent);

internal sealed record BackupItem(string Filename, string Generation, DateTimeOffset? PublishedUtc, long Bytes)
{
    public string Summary => $"{Generation} · {Published} · {Size}";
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
