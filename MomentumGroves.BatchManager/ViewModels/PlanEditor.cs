using MomentumGroves.BatchManager.Models;
using MomentumGroves.BatchManager.Services;

namespace MomentumGroves.BatchManager.ViewModels;

internal sealed class PlanEditor(Planner planner)
{
    internal Plan Plan => planner.Current;

    /// <summary>
    /// Graph changes invalidate previously approved unattended actions.
    /// </summary>
    internal void Configure(string action, string[] parents, string retries, string delay)
    {
        if (!int.TryParse(retries, out int limit) || !int.TryParse(delay, out int seconds))
        {
            throw new FormatException();
        }
        var rules = new Dictionary<string, Policy>(Plan.Rules) { [action] = new(parents, limit, seconds) };
        planner.Save(new Plan(rules, Plan.Schedules.Select(s => s with { Enabled = false, Next = null }).ToArray()));
    }

    /// <summary>
    /// Create or edit disabled. Enabling is a separate confirmation for the current graph.
    /// </summary>
    internal void Edit(Schedule? previous, string action, string frequency, DateTime? start, string time)
    {
        if (start == null || !TimeOnly.TryParseExact(time, "HH:mm",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var clock))
        {
            throw new FormatException();
        }
        var row = new Schedule(previous?.Id ?? Guid.NewGuid().ToString("N"), action, frequency,
            DateOnly.FromDateTime(start.Value), clock, Last: previous?.Action == action ? previous.Last : null,
            Result: previous?.Action == action ? previous.Result : "Never run");
        Replace(previous, row);
    }

    /// <summary>
    /// Commit an approved next instant or disable without changing past results.
    /// </summary>
    internal void Toggle(Schedule row)
    {
        var now = DateTimeOffset.UtcNow;
        DateTimeOffset? next = row.Enabled ? null :
            row.Following(row.Last is { } last && last > now ? last : now) ?? throw new FormatException();
        Replace(row, row with { Enabled = !row.Enabled, Next = next });
    }

    /// <summary>
    /// Preserve unrelated schedules and all execution journals.
    /// </summary>
    internal void Replace(Schedule? previous, Schedule? replacement)
    {
        var list = Plan.Schedules.Where(s => s != previous).ToList();
        if (replacement != null)
        {
            list.Add(replacement);
        }
        planner.Save(Plan with { Schedules = list.ToArray() });
    }
}
