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
    double Seconds = 0)
{
    public string Label => Job switch
    {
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

    public string DisplayState => Code == 76 ? "Cancelled" : State;
    public string Elapsed => Ended == null || State == "Skipped" ? "—" : $"{Seconds:N2} s";
    public string Message => Code switch
    {
        40 when Profile == "fault" => "Simulated corruption detected. Existing backups are unchanged.",
        51 => "Backup published. Check file locks and permissions before the next run.",
        75 => "Wait for the other run to finish, then check folder permissions.",
        76 => "Cancelled or timed out. Check backup history before retrying.",
        _ => Detail
    };
}

internal sealed record SavedRun(string Id, string Title);
