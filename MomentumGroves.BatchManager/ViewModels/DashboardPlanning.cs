using MomentumGroves.BatchManager.Models;
using MomentumGroves.BatchManager.Services;

namespace MomentumGroves.BatchManager.ViewModels;

internal sealed partial class DashboardModel
{
    internal Planner Planner { get; } = new();
    private readonly Dictionary<string, string> chainStates = [];
    public string PlanningStatus => Planner.Available
        ? $"{Planner.Current.Schedules.Count(s => s.Enabled)} enabled · Europe/Copenhagen · runs only while open"
        : "Planning unavailable. Close other managers or check the local plan and permissions. Live runs suspended.";
    public string[] States { get; } = ["All results", "Successful", "Warnings", "Failed", "Blocked", "Cancelled", "Timed out", "Active or interrupted"];
    public string[] Triggers { get; } = ["All triggers", "Manual", "Scheduled", "Manual retry"];
    public string FilterState { get; set; } = "All results";
    public string FilterTrigger { get; set; } = "All triggers";
    public DateTime? From { get; set; }
    public DateTime? Through { get; set; }
    private SavedRun[] FilteredRuns => allRuns.Where(r =>
        (FilterState == States[0] || FilterState == r.State) &&
        (FilterTrigger == Triggers[0] || FilterTrigger == r.Trigger) &&
        (From == null || r.Start?.LocalDateTime.Date >= From.Value.Date) &&
        (Through == null || r.Start?.LocalDateTime.Date <= Through.Value.Date)).ToArray();

    /// <summary>
    /// Refreshes the filtered history and plan summary after operator edits.
    /// </summary>
    internal void RefreshControls()
    {
        Notify();
    }

    /// <summary>
    /// Keep parallel branches separate from the selected root's stage list.
    /// </summary>
    private void Track(string action, string state, Entry[] entries)
    {
        chainStates[action] = state;
        if (entries.LastOrDefault() is { Job: "controller", Ended: { } ended } &&
            !state.StartsWith("Running", StringComparison.Ordinal))
        {
            Remember(new ActionResult("live", action, state, ended));
            ShowOverview();
        }
        Status = ActionName + " · " + string.Join(" · ", chainStates.Select(p => $"{p.Key} {p.Value}"));
        if (Selected?.RunAction == action)
        {
            events.Clear();
            events.AddRange(entries);
            Jobs = Selected.Stages.Select(job => entries.LastOrDefault(e => e.Job == job)
                ?? new Entry("", "live", job, "Pending")).ToArray();
            if (entries.Length > 0)
            {
                ShowLog(entries[0].Run);
            }
        }
        Notify();
    }

    /// <summary>
    /// Manual recovery never replays a publishing prerequisite.
    /// </summary>
    internal bool CanRetry(SavedRun run)
    {
        return Planner.Available && Ready && PageSelection?.Operation == run.Action &&
            run.State == "Failed" && allRuns.Contains(run) && Planner.Current.Order(run.Action).All(Plan.Repeatable);
    }

    /// <summary>
    /// Record the result only against the occurrence claimed by this dashboard.
    /// </summary>
    private void SaveOutcome(Schedule claimed)
    {
        try
        {
            var plan = Planner.Current;
            Planner.Save(plan with { Schedules = plan.Schedules.Select(s =>
                s.Id == claimed.Id && s.Last == claimed.Last ? s with { Result = Outcome } : s).ToArray() });
        }
        catch (Exception)
        {
            Planner.Dispose();
        }
    }

    /// <summary>
    /// Dispatcher ticks serialize claims. Never run through an open confirmation dialog.
    /// </summary>
    internal async Task TickAsync(bool dialog)
    {
        if (!Planner.Available || dialog)
        {
            return;
        }
        try
        {
            var previous = Planner.Current;
            var schedule = Planner.Claim(Busy);
            if (previous != Planner.Current)
            {
                _ = LoadOverviewAsync();
                Notify();
            }
            if (schedule == null)
            {
                if (previous != Planner.Current && Ready && Selected?.IsLive == true && !Selected.IsRestore)
                {
                    await RefreshAsync();
                }
                return;
            }
            var target = Plan.Targets.Single(w => w.RunAction == schedule.Action);
            practiceFilter = false;
            category = Categories[0];
            ApplyFilters();
            Navigate(Array.IndexOf(filtered, target) / PageSize + 1);
            PageSelection = target;
            await RunAsync(schedule.Action, schedule);
        }
        catch (Exception)
        {
            Planner.Dispose();
            Notify();
        }
    }
}
