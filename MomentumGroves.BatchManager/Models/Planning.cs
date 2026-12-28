using System.Text.Json.Serialization;

namespace MomentumGroves.BatchManager.Models;

internal sealed record Policy(string[] Requires, int Retries, int DelaySeconds)
{
    internal static readonly Policy Empty = new([], 0, 30);
}

internal sealed record Schedule(string Id, string Action, string Frequency, DateOnly Start, TimeOnly Time,
    bool Enabled = false, DateTimeOffset? Next = null, DateTimeOffset? Last = null, string Result = "Never run")
{
    [JsonIgnore]
    public string Summary => $"{Action} · {Frequency} from {Start:yyyy-MM-dd} {Time:HH:mm} · " +
        (Enabled ? $"Next {Local(Next)}" : "Disabled") + $" · {Local(Last)} {Result}";

    internal static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Copenhagen");

    /// <summary>
    /// Formats instants with their local offset so a repeated hour is unambiguous.
    /// </summary>
    internal static string Local(DateTimeOffset? value)
    {
        return value == null ? "" : TimeZoneInfo.ConvertTime(value.Value, Zone).ToString("yyyy-MM-dd HH:mm zzz");
    }

    /// <summary>
    /// Skip nonexistent wall times and short months. Use the first occurrence of a repeated hour.
    /// </summary>
    internal DateTimeOffset? Following(DateTimeOffset after)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(after, Zone).DateTime);
        var date = today > Start ? today : Start;
        for (int i = 0; i < 100 && date.Year < 9999; i++, date = date.AddDays(1))
        {
            if (Frequency == "Once" && date != Start)
            {
                return null;
            }
            if ((Frequency == "Weekly" && date.DayOfWeek != Start.DayOfWeek) ||
                (Frequency == "Monthly" && date.Day != Start.Day))
            {
                continue;
            }
            var wall = date.ToDateTime(Time);
            if (Zone.IsInvalidTime(wall))
            {
                continue;
            }
            var offset = Zone.IsAmbiguousTime(wall) ? Zone.GetAmbiguousTimeOffsets(wall).Max() : Zone.GetUtcOffset(wall);
            var instant = new DateTimeOffset(wall, offset).ToUniversalTime();
            if (instant > after)
            {
                return instant;
            }
        }
        return null;
    }
}

internal sealed record Plan(Dictionary<string, Policy> Rules, Schedule[] Schedules)
{
    internal static readonly Workflow[] Targets = Workflow.Catalog.Where(w => w.IsLive && !w.IsRestore).ToArray();
    internal static readonly string[] Frequencies = ["Once", "Daily", "Weekly", "Monthly"];

    /// <summary>
    /// Only these complete assessments are repeatable without publication or retention side effects.
    /// </summary>
    internal static bool Repeatable(string action)
    {
        return action is "audit" or "integrity" or "health";
    }

    /// <summary>
    /// Gets the effective configuration for a registered operation.
    /// </summary>
    internal Policy For(string action)
    {
        return Rules.GetValueOrDefault(action, Policy.Empty);
    }

    /// <summary>
    /// Validates the complete graph, including unreachable nodes, before saving or dispatching.
    /// </summary>
    /// <exception cref="System.IO.InvalidDataException">A schedule, policy or dependency is invalid.</exception>
    internal void Validate()
    {
        var known = Targets.Select(workflow => workflow.RunAction).ToHashSet();
        ValidateSchedules(known);
        foreach (var (action, rule) in Rules)
        {
            ValidatePolicy(action, rule, known);
        }

        CheckCycles();
    }

    /// <summary>
    /// Checks schedule identities and registration before inspecting recurrence.
    /// </summary>
    /// <param name="known">Registered live targets.</param>
    /// <exception cref="System.IO.InvalidDataException">A schedule is duplicated or invalid.</exception>
    private void ValidateSchedules(HashSet<string> known)
    {
        var identifiers = new HashSet<string>();
        foreach (var schedule in Schedules)
        {
            if (!identifiers.Add(schedule.Id) || !Guid.TryParseExact(schedule.Id, "N", out _) ||
                !known.Contains(schedule.Action) || !Frequencies.Contains(schedule.Frequency) || !ValidTiming(schedule))
            {
                throw new System.IO.InvalidDataException();
            }
        }
    }

    /// <summary>
    /// Checks that an enabled occurrence is a valid, unconsumed local slot.
    /// </summary>
    /// <param name="schedule">Stored schedule.</param>
    /// <returns>Whether the next occurrence is consistent with the schedule.</returns>
    private static bool ValidTiming(Schedule schedule)
    {
        if (schedule.Start.Year is < 1900 or > 9998 || schedule.Enabled != schedule.Next.HasValue)
        {
            return false;
        }

        if (schedule.Next is not { } next)
        {
            return true;
        }

        return next > DateTimeOffset.MinValue && !(next <= schedule.Last) && schedule.Following(next.AddTicks(-1)) == next;
    }

    /// <summary>
    /// Validates prerequisite identities and bounded retry settings before scheduling.
    /// </summary>
    /// <param name="action">Consumer operation.</param>
    /// <param name="rule">Dependency and retry policy.</param>
    /// <param name="known">Registered targets.</param>
    /// <exception cref="System.IO.InvalidDataException">The policy could dispatch an invalid or unsafe retry.</exception>
    private static void ValidatePolicy(string action, Policy rule, HashSet<string> known)
    {
        if (!known.Contains(action) || rule.Requires.Any(parent => !known.Contains(parent)) ||
            rule.Requires.Distinct().Count() != rule.Requires.Length)
        {
            throw new System.IO.InvalidDataException();
        }

        if (rule.Retries is < 0 or > 5 || rule.DelaySeconds is < 1 or > 3600 || (!Repeatable(action) && rule.Retries != 0))
        {
            throw new System.IO.InvalidDataException();
        }
    }

    /// <summary>
    /// Removes dependency-free waves until all configured actions have been resolved.
    /// </summary>
    /// <exception cref="System.IO.InvalidDataException">Dependencies form a cycle.</exception>
    private void CheckCycles()
    {
        var pending = Rules.Keys.ToHashSet();
        while (pending.Count > 0)
        {
            var ready = pending.Where(action => !For(action).Requires.Any(pending.Contains)).ToArray();
            if (ready.Length == 0)
            {
                throw new System.IO.InvalidDataException();
            }
            pending.ExceptWith(ready);
        }
    }

    /// <summary>
    /// Finds each shared prerequisite once, before its consumers.
    /// </summary>
    internal string[] Order(string root)
    {
        var result = new List<string>();
        Visit(root, result);
        return result.ToArray();
    }

    /// <summary>
    /// Traverses a previously validated graph.
    /// </summary>
    private void Visit(string node, List<string> result)
    {
        if (result.Contains(node))
        {
            return;
        }
        foreach (string parent in For(node).Requires)
        {
            Visit(parent, result);
        }
        result.Add(node);
    }

    /// <summary>
    /// Describes exactly which operations the operator is authorizing.
    /// </summary>
    internal string Describe(string root)
    {
        var nodes = Order(root);
        return string.Join("\n", nodes.Select(a => $"{a} ← {string.Join(" + ", For(a).Requires.DefaultIfEmpty("start"))} · retries {For(a).Retries}")) +
            (nodes.Contains("backup") ? "\nBackup publishes and retains the latest two." : "") +
            (nodes.Contains("export") ? "\nExport writes plaintext personal CSV files." : "");
    }

    /// <summary>
    /// Advances due slots once without replaying missed work or launching overlapping actions.
    /// </summary>
    /// <param name="opened">Time at which schedule ownership began.</param>
    /// <param name="now">Current scheduling instant.</param>
    /// <param name="busy">Whether a workflow already owns the execution slot.</param>
    /// <returns>Replacement rows, one eligible claim at most, and whether persistence is needed.</returns>
    public (Schedule[] Rows, Schedule? Claimed, bool Changed) Advance(DateTimeOffset opened, DateTimeOffset now, bool busy)
    {
        Schedule? claimed = null;
        var rows = Schedules.ToArray();
        bool changed = false;
        for (int index = 0; index < rows.Length; index++)
        {
            var row = rows[index];
            if (!row.Enabled || row.Next is not { } due || due > now)
            {
                continue;
            }
            string result = due < opened || now - due >= TimeSpan.FromMinutes(1) ? "Missed" :
                busy || claimed != null ? "Blocked · overlap" : "Claimed · check history if interrupted";
            var next = row.Following(now);
            rows[index] = row with { Next = next, Last = due, Enabled = next != null, Result = result };
            if (result.StartsWith("Claimed", StringComparison.Ordinal))
            {
                claimed = rows[index];
            }
            changed = true;
        }
        return (rows, claimed, changed);
    }
}
