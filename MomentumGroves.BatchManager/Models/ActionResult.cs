namespace MomentumGroves.BatchManager.Models;

internal sealed record ActionResult(string Profile, string Action, string DisplayState, DateTimeOffset Ended)
{
    internal bool IsFinal => DisplayState is "Successful" or "Warnings" or "Failed" or "Cancelled" or "Timed out" or "Blocked";
}

internal sealed record WorkflowOverview(string Name, ActionResult Run, ActionResult Validate);
