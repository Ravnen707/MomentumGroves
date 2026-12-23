using System.ComponentModel;
using MomentumGroves.BatchManager.Models;
using MomentumGroves.BatchManager.Services;

namespace MomentumGroves.BatchManager.ViewModels;

internal sealed partial class DashboardModel
{
    private readonly Dictionary<(string, string), ActionResult> latest = [];
    public WorkflowOverview[] Overview { get; private set; } = [];
    public string OverviewNotice { get; private set; } = "";
    public bool CanCheckBackups => Ready && PageSelection?.CanCheckIntegrity == true;

    /// <summary>
    /// Ignore category, page and history filters. The profile separates live, practice and fault actions.
    /// </summary>
    private void ShowOverview()
    {
        Overview = Workflow.Catalog.Where(w => w.IsPractice == Practice)
            .Select(w => new WorkflowOverview(w.Name, ResultFor(w.Profile, w.RunAction), ResultFor(w.Profile, w.ProbeAction)))
            .ToArray();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Overview)));
    }

    /// <summary>
    /// Use the neutral stage colour until this action has a recorded completion.
    /// </summary>
    private ActionResult ResultFor(string profile, string action)
    {
        return latest.GetValueOrDefault((profile, action)) ?? new ActionResult(profile, action, "Pending", default);
    }

    /// <summary>
    /// Merge by finish time so a delayed history read cannot replace a newer completion.
    /// </summary>
    private void Remember(ActionResult result)
    {
        if (result.IsFinal && result.Ended > ResultFor(result.Profile, result.Action).Ended)
        {
            latest[(result.Profile, result.Action)] = result;
        }
    }

    /// <summary>
    /// Load persisted results independently of the currently monitored execution.
    /// </summary>
    private async Task LoadOverviewAsync()
    {
        try
        {
            foreach (var result in await Task.Run(Journal.LatestActions))
            {
                Remember(result);
            }
            ShowOverview();
        }
        catch (Exception)
        {
            OverviewNotice = "Cannot read action history. Check journal access.";
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(OverviewNotice)));
        }
    }

    /// <summary>
    /// Persist only the final Validate status. Run details already have their own journal.
    /// </summary>
    private async Task CompleteOverviewAsync(Workflow workflow, string action, Journal journal)
    {
        if (action != workflow.RunAction && action != workflow.ProbeAction)
        {
            return;
        }
        var result = new ActionResult(workflow.Profile, action, Outcome,
            events.LastOrDefault(e => e.Job == "controller")?.Ended ?? DateTimeOffset.UtcNow);
        Remember(result);
        ShowOverview();
        if (journal.Transient)
        {
            try
            {
                await Task.Run(() => journal.SaveValidation(result));
            }
            catch (Exception)
            {
                OverviewNotice = "Validation result could not be saved. Check journal write access.";
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(OverviewNotice)));
            }
        }
    }
}
