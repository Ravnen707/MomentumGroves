namespace MomentumGroves.BatchManager.Models;

internal sealed record Entry(
    string Run,
    string Profile,
    string Job,
    string State,
    int? Code = null,
    string Detail = "",
    DateTimeOffset? Started = null,
    DateTimeOffset? Ended = null,
    double Seconds = 0,
    CheckResult[]? Checks = null,
    RunContext? Context = null)
{
    public string Report => Checks == null ? "" : string.Concat(Checks.Select(check => check.Line));

    public string Label => Job switch
    {
        "probe-audit" => "Check security catalog access",
        "audit" => "Inspect grants, roles and row security",
        "probe-health" => "Check diagnostic dependencies",
        "probe-integrity" => "Check read-only database access",
        "probe-export" => "Check export storage and table access",
        "health" => "Assess infrastructure and services",
        "integrity" => "Inspect schema and application records",
        "export" => "Write, verify and publish CSV files",
        "probe-paths" => "Check configuration and folder access",
        "probe-source" when Profile == "live" => "Check Supabase read permissions",
        "probe-source" => "Check synthetic data provider",
        "probe-input" => "Check SQLite and selected backup access",
        "preflight" => "Check backup location",
        "connect" when Profile != "live" => "Check practice storage",
        "connect" => "Verify Supabase access",
        "create" => "Create snapshot",
        "validate" => "Check snapshot integrity",
        "publish" => "Publish and apply retention",
        "restore-connect" => "Check isolated SQLite connection",
        "select" => "Validate selected backup",
        "restore" => "Restore, compare schema and rows, then close",
        "history" => "Validate saved backups",
        "report" => "Record execution summary",
        "controller" => "Ansible controller",
        _ => Job
    };

    public string DisplayState => Code == 77 ? "Timed out" : Code == 76 ? "Cancelled" :
        State == "Successful" && Checks?.Any(c => c.State == "Warning") == true ? "Warnings" : State;
    public string Elapsed => Ended == null || State == "Skipped" ? "—" : $"{Seconds:N2} s";
    public string Message => Code switch
    {
        40 when Profile == "fault" => "Simulated corruption detected. Existing backups are unchanged.",
        51 => "Backup published. Check file locks and permissions before the next run.",
        77 => "Time limit exceeded. Check the last completed stage and any publication before retrying.",
        75 => "Wait for the other run to finish, then check folder permissions.",
        76 when Job is "audit" or "health" or "integrity" or "export" || Job.StartsWith("probe-", StringComparison.Ordinal)
            => "Cancelled or timed out. Review the last completed stage.",
        76 => "Cancelled or timed out. Check backup history before retrying.",
        _ => Detail
    };
}

internal sealed record CheckResult(string Name, string State, string Detail, long Count, string[] Identifiers)
{
    public string Line => $"\n    [{State}] {Name} · {Detail}" +
        (Count > 0 ? $" ({Count:N0})" : "") +
        (Identifiers.Length == 0 ? "" : $" · {string.Join(", ", Identifiers)}");
}

internal sealed record RunContext(string Chain, string Trigger, string[] Parents, string? RetryOf,
    int Attempt, string? Schedule)
{
    /// <summary>
    /// Compares the complete attempt identity across independently deserialized controller events.
    /// </summary>
    internal bool Matches(RunContext? other)
    {
        return other != null && Chain == other.Chain && Trigger == other.Trigger && RetryOf == other.RetryOf &&
            Attempt == other.Attempt && Schedule == other.Schedule && Parents != null && other.Parents != null &&
            Parents.SequenceEqual(other.Parents);
    }
}

internal sealed record SavedRun(string Id, string Title, string State, DateTimeOffset? Start,
    string Trigger, string Action, RunContext? Context);
