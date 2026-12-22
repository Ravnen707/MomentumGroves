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
    internal void Validate()
    {
        var known = Targets.Select(w => w.RunAction).ToHashSet();
        if (Schedules.Select(s => s.Id).Distinct().Count() != Schedules.Length ||
            Schedules.Any(s => !Guid.TryParseExact(s.Id, "N", out _) || !known.Contains(s.Action) ||
                !Frequencies.Contains(s.Frequency) || s.Enabled != s.Next.HasValue || s.Start.Year is < 1900 or > 9998 ||
                (s.Next is { } next && (next <= s.Last || s.Following(next.AddTicks(-1)) != next))))
        {
            throw new System.IO.InvalidDataException();
        }
        var pending = Rules.Keys.ToHashSet();
        foreach (var (action, rule) in Rules)
        {
            if (!known.Contains(action) || rule.Requires.Any(p => !known.Contains(p)) ||
                rule.Requires.Distinct().Count() != rule.Requires.Length ||
                rule.Retries is < 0 or > 5 || rule.DelaySeconds is < 1 or > 3600 ||
                (!Repeatable(action) && rule.Retries != 0))
            {
                throw new System.IO.InvalidDataException();
            }
        }
        while (pending.Count > 0)
        {
            var ready = pending.Where(a => !For(a).Requires.Any(pending.Contains)).ToArray();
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
}
