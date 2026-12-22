using System.Globalization;
using System.IO;

namespace MomentumGroves.BatchManager.Models;

internal sealed record Workflow(string Category, string Name, string Description, string Profile,
    bool HasFolder, bool CanCheckIntegrity, string[] Stages, string? Operation = null)
{
    public bool HasBackupHistory => Operation == null;
    public string FolderToolTip => Operation == "export" ? "Open export folder" : "Open backup folder";
    public string RunAction => Operation ?? (IsRestore ? "restore" : "backup");
    public string ProbeAction => Operation != null ? "probe-" + Operation : IsRestore ? "probe-restore" : "probe";
    public string[] Prerequisites => Operation != null ? [ProbeAction, "report"] : IsRestore ? RestoreProbeStages : ProbeStages;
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
        if (events.Count < 2 || events[^1] is not { Job: "controller", State: "Successful", Code: 0, Ended: not null })
        {
            return false;
        }
        var first = events[0];
        if (events.Any(e => e.Run != first.Run || e.Profile != first.Profile) ||
            events.Skip(1).SkipLast(1).Any(e => e.Job == "controller") ||
            (first.Context == null ? events[^1].Context != null : !first.Context.Matches(events[^1].Context)))
        {
            return false;
        }
        var stages = events.Where(e => e.Job != "controller" && e.State != "Running").ToArray();
        var operation = Catalog.FirstOrDefault(w => w.Operation != null &&
            (events[0].Detail == w.RunAction || events[0].Detail == w.ProbeAction));
        if ((operation != null || first.Context != null) &&
            first is not { Job: "controller", State: "Running", Code: null, Ended: null, Profile: "live" })
        {
            return false;
        }
        string[] plan = events[0].Detail switch
        {
            _ when operation != null => events[0].Detail == operation.RunAction ? operation.Stages : operation.Prerequisites,
            "restore" when stages.FirstOrDefault()?.Job == "preflight" => ["preflight", "select", "restore", "report"],
            "restore" => RestoreStages,
            "probe" => ProbeStages,
            "probe-restore" => RestoreProbeStages,
            "check" => IntegrityStages,
            "backup" => BackupStages,
            _ => stages.Any(e => e.Job == "history") ? IntegrityStages : BackupStages
        };
        if (operation != null && events[0].Detail == operation.RunAction)
        {
            var checks = stages.LastOrDefault(stage => stage.Job == operation.Operation)?.Checks;
            bool export = operation.Operation == "export";
            if (checks == null || checks.Length < 2 ||
                checks.Any(c => c == null || c.State is not ("Passed" or "Warning") || c.Name == null ||
                    c.Detail == null || c.Count < 0 || c.Identifiers == null || c.Identifiers.Any(id => id == null)) ||
                checks.Select(c => c.Name).Distinct().Count() != checks.Length ||
                checks[^1].Name != (export ? "Published" : "Assessment") ||
                checks[^1].State != (checks.SkipLast(1).Any(c => c.State == "Warning") ? "Warning" : "Passed") ||
                (export && (checks[^1].State != "Passed" || checks[^1].Count != checks.Length - 1)))
            {
                return false;
            }
        }
        return events[^2].Job == "report" && events[^2].State == "Successful" &&
               stages.Select(e => e.Job).SequenceEqual(plan) &&
               stages.All(e => e is { State: "Successful", Code: 0, Ended: not null });
    }

    /// <summary>
    /// Registers one independent live job with its prerequisite and result stages.
    /// </summary>
    private static Workflow Live(string name, string description, string operation)
    {
        return new Workflow("Operations", name, description, "live", operation == "export", false,
            ["probe-" + operation, operation, "report"], operation);
    }

    /// <summary>
    /// Maps historical backup actions and separate operations to their owning list entry.
    /// </summary>
    internal static string HistoryKey(string action)
    {
        return action == "restore" || Catalog.Any(w => w.Operation == action) ? action : "backup";
    }

    // Append registrations here. Stable ordering preserves registration order within each environment.
    private static readonly Workflow[] Registrations =
    [
        new("Backup", "Supabase backup", "Live application data", "live", true, true, BackupStages),
        new("Backup", "Practice backup", "Synthetic data", "practice", true, true, BackupStages),
        new("Backup", "Validation failure", "Practice failure simulation", "fault", false, false, BackupStages),
        new("Verification", "Backup Restore Verification", "Practice snapshot in private memory", "practice", true, false, RestoreStages),
        new("Verification", "Backup Restore Verification", "Saved live snapshot in private memory", "live", true, false, RestoreStages),
        Live("System Health Check", "Check services, configuration and storage", "health"),
        Live("Database Integrity Check", "Inspect schema, relationships and data rules", "integrity"),
        Live("Database Security Audit", "Review database grants, roles and row security", "audit"),
        Live("Data Export", "Publish verified CSV files to private storage", "export")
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
    public string Size => Bytes >= 1048576 ? $"{Bytes / 1048576d:N1} MiB" : $"{Bytes / 1024d:N1} KiB";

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
