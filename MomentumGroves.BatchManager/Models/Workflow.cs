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
    /// <param name="events">Run events in journal order.</param>
    /// <returns>Whether the journal confirms every required stage and check.</returns>
    internal static bool Succeeded(IReadOnlyList<Entry> events)
    {
        if (!ConsistentRun(events))
        {
            return false;
        }

        var first = events[0];
        var operation = Catalog.FirstOrDefault(workflow => workflow.Operation != null &&
            (first.Detail == workflow.RunAction || first.Detail == workflow.ProbeAction));
        if ((operation != null || first.Context != null) &&
            first is not { Job: "controller", State: "Running", Code: null, Ended: null, Profile: "live" })
        {
            return false;
        }

        var stages = events.Where(entry => entry.Job != "controller" && entry.State != "Running").ToArray();
        if (!stages.Select(stage => stage.Job).SequenceEqual(ExpectedStages(first.Detail, operation, stages)) ||
            !stages.All(stage => stage is { State: "Successful", Code: 0, Ended: not null }))
        {
            return false;
        }

        if (operation == null || first.Detail != operation.RunAction)
        {
            return true;
        }

        var checks = stages.LastOrDefault(stage => stage.Job == operation.Operation)?.Checks;
        return ValidAssessment(checks, operation.Operation == "export");
    }

    /// <summary>
    /// Checks controller boundaries and prevents mixing different runs, profiles or contexts.
    /// </summary>
    /// <param name="events">Events from the controller journal.</param>
    /// <returns>Whether the run has a consistent identity and terminal report.</returns>
    private static bool ConsistentRun(IReadOnlyList<Entry> events)
    {
        if (events.Count < 2 || events[^1] is not { Job: "controller", State: "Successful", Code: 0, Ended: not null } ||
            events[^2] is not { Job: "report", State: "Successful" })
        {
            return false;
        }

        var first = events[0];
        var last = events[^1];
        return events.All(entry => entry.Run == first.Run && entry.Profile == first.Profile) &&
               !events.Skip(1).SkipLast(1).Any(entry => entry.Job == "controller") &&
               (first.Context == null ? last.Context == null : first.Context.Matches(last.Context));
    }

    /// <summary>
    /// Resolves the stage sequence for live checks and current or historical snapshot workflows.
    /// </summary>
    /// <param name="action">Controller action.</param>
    /// <param name="operation">Registered operational workflow, if applicable.</param>
    /// <param name="stages">Completed stage records.</param>
    /// <returns>Ordered job names including the report.</returns>
    private static string[] ExpectedStages(string action, Workflow? operation, Entry[] stages)
    {
        return action switch
        {
            _ when operation != null => action == operation.RunAction ? operation.Stages : operation.Prerequisites,
            "restore" when stages.FirstOrDefault()?.Job == "preflight" => ["preflight", "select", "restore", "report"],
            "restore" => RestoreStages,
            "probe" => ProbeStages,
            "probe-restore" => RestoreProbeStages,
            "check" => IntegrityStages,
            "backup" => BackupStages,
            _ => stages.Any(stage => stage.Job == "history") ? IntegrityStages : BackupStages
        };
    }

    /// <summary>
    /// Validates assessment totals, warning propagation and export publication counts.
    /// </summary>
    /// <param name="checks">Individual checks followed by the summary.</param>
    /// <param name="export">Whether publication must be confirmed.</param>
    /// <returns>Whether the result is complete and consistent.</returns>
    private static bool ValidAssessment(CheckResult[]? checks, bool export)
    {
        if (checks == null || checks.Length < 2 || !checks.All(ValidCheck) ||
            checks.Select(check => check.Name).Distinct().Count() != checks.Length)
        {
            return false;
        }

        var summary = checks[^1];
        var hasWarning = checks.SkipLast(1).Any(check => check.State == "Warning");
        if (summary.State != (hasWarning ? "Warning" : "Passed"))
        {
            return false;
        }

        return export
            ? summary is { Name: "Published", State: "Passed" } && summary.Count == checks.Length - 1
            : summary.Name == "Assessment";
    }

    /// <summary>
    /// Checks the fields required for a successful or warning result.
    /// </summary>
    /// <param name="check">Deserialized check result.</param>
    /// <returns>Whether all required values are present and valid.</returns>
    private static bool ValidCheck(CheckResult? check)
    {
        return check is { State: "Passed" or "Warning", Name: not null, Detail: not null, Count: >= 0, Identifiers: not null } &&
               check.Identifiers.All(identifier => identifier != null);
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

    /// <summary>
    /// Resolves dispatch failures before checking completed work and warnings.
    /// </summary>
    /// <param name="code">Controller or deadline exit code.</param>
    /// <param name="events">Complete journal for the attempt.</param>
    /// <param name="jobs">Final stage states shown to the operator.</param>
    /// <returns>The final dashboard classification.</returns>
    public static string Outcome(int code, IReadOnlyList<Entry> events, Entry[] jobs)
    {
        var failure = jobs.FirstOrDefault(job => job.State == "Failed");
        if (code == 78)
        {
            return "Blocked";
        }

        if (code == 77 || failure?.Code == 77)
        {
            return "Timed out";
        }

        if (code == 76 || failure?.Code == 76)
        {
            return "Cancelled";
        }

        if (code != 0 || !Succeeded(events) || jobs.Any(job => job.State != "Successful"))
        {
            return "Failed";
        }

        return events.Any(entry => entry.Checks?.Any(check => check.State == "Warning") == true) ? "Warnings" : "Successful";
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
