using MomentumGroves.BatchManager.Models;

namespace MomentumGroves.BatchManager.Services;

internal sealed record Attempt(string Id, int Code, Entry[] Events)
{
    internal bool Passed => Code == 0 && Workflow.Succeeded(Events);
}

internal sealed class ExecutionChain(Plan plan, string root, string trigger, string? schedule,
    string? original, Action<string, string, Entry[]> progress, CancellationToken token, CancellationToken deadline)
{
    private readonly string chain = Guid.NewGuid().ToString("N");
    private readonly Dictionary<string, Attempt> finished = [];

    /// <summary>
    /// Join complete predecessor attempts in this chain only. Serialize publishing operations.
    /// </summary>
    internal async Task<Attempt> RunAsync()
    {
        plan.Validate();
        var remaining = plan.Order(root).ToList();
        while (remaining.Count > 0)
        {
            var ready = remaining.Where(a => plan.For(a).Requires.All(finished.ContainsKey)).ToArray();
            var wave = ready.Where(Plan.Repeatable).ToArray();
            if (wave.Length == 0)
            {
                wave = [ready.First()];
            }
            var results = await Task.WhenAll(wave.Select(RunNodeAsync));
            for (int i = 0; i < wave.Length; i++)
            {
                finished.Add(wave[i], results[i]);
                remaining.Remove(wave[i]);
            }
        }
        return finished[root];
    }

    /// <summary>
    /// Retry a complete repeatable job only on the explicit transient Batch contract.
    /// </summary>
    /// <param name="action">Validated plan target.</param>
    /// <returns>The final attempt including its journal.</returns>
    private async Task<Attempt> RunNodeAsync(string action)
    {
        var policy = plan.For(action);
        var parents = policy.Requires.Select(parent => finished[parent].Id).ToArray();
        var failed = policy.Requires.Where(parent => !finished[parent].Passed).ToArray();
        string? retry = action == root ? original : null;
        for (int number = 1; ; number++)
        {
            var context = new RunContext(chain, trigger, parents, retry, number, schedule);
            var result = await ExecuteAsync(action, context, failed);
            if (number > policy.Retries || !TransientFailure(action, result))
            {
                return result;
            }
            retry = result.Id;
            progress(action, $"Transient failure · retry in {policy.DelaySeconds}s", result.Events);
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(policy.DelaySeconds), token);
            }
            catch (OperationCanceledException)
            {
                // Next iteration records cancellation without launching a process.
            }
        }
    }

    /// <summary>
    /// Requires a completed failed report and an explicit retryable read-only failure.
    /// </summary>
    /// <param name="action">Attempted action.</param>
    /// <param name="result">Completed process and journal.</param>
    /// <returns>Whether this attempt permits another try.</returns>
    private static bool TransientFailure(string action, Attempt result)
    {
        if (!Plan.Repeatable(action) || result.Code is 0 or 70 or 76 or 77)
        {
            return false;
        }

        return result.Events.LastOrDefault() is { Job: "controller", State: "Failed", Ended: not null } &&
               result.Events.ElementAtOrDefault(^2) is { Job: "report", State: "Failed", Code: 1, Ended: not null } &&
               result.Events.Any(entry => entry.Code == 65 && entry.State == "Failed" &&
                   (entry.Job == action || entry.Job == "probe-" + action));
    }

    /// <summary>
    /// Allocate a new journal for each attempt, including blocked and cancelled nodes.
    /// </summary>
    /// <param name="action">Requested action.</param>
    /// <param name="context">Chain and retry identity.</param>
    /// <param name="failed">Unsuccessful prerequisites.</param>
    /// <returns>The reconciled controller result.</returns>
    private async Task<Attempt> ExecuteAsync(string action, RunContext context, string[] failed)
    {
        string id = Guid.NewGuid().ToString("N");
        var journal = new Journal(id);
        var start = DateTimeOffset.UtcNow;
        int code = 70;
        string message = "Check Windows Batch build, local configuration, WSL and Ansible.";
        string state = "Failed";
        try
        {
            if (token.IsCancellationRequested)
            {
                code = deadline.IsCancellationRequested ? 77 : 76;
                message = code == 77 ? "Chain deadline exceeded before launch." : "Chain cancelled before launch.";
            }
            else if (failed.Length != 0)
            {
                state = "Blocked";
                code = 78;
                message = "Resolve unsuccessful prerequisites: " + string.Join(", ", failed);
            }
            else
            {
                code = await MonitorControllerAsync(id, action, context, journal);
            }
        }
        catch (Exception)
        {
            code = token.IsCancellationRequested ? 76 : 70;
        }
        if (deadline.IsCancellationRequested && code != 0)
        {
            code = 77;
        }
        Entry[] rows;
        try
        {
            journal.RecordLaunchFailure("live", start, code == 0 ? 70 : code, message, action, context, state);
            rows = new Journal(id).Read();
            if (!MatchesAttempt(rows, action, context, code))
            {
                rows = [];
            }
        }
        catch (Exception)
        {
            rows = [];
        }
        if (rows.LastOrDefault() is not { Job: "controller", Ended: not null })
        {
            code = deadline.IsCancellationRequested || code == 77 ? 77 : token.IsCancellationRequested || code == 76 ? 76 : 70;
            rows = [.. rows, new Entry(id, "live", "controller", "Failed", code,
                "Incomplete journal. Check controller and publication history.", start, DateTimeOffset.UtcNow, Context: context)];
        }
        var result = new Attempt(id, code, rows);
        progress(action, result.Passed ? (rows.Any(entry => entry.DisplayState == "Warnings") ? "Warnings" : "Successful") :
            rows[^1].DisplayState == "Successful" ? "Failed" : rows[^1].DisplayState, rows);
        return result;
    }

    /// <summary>
    /// Forwards partial progress while always awaiting the launched controller.
    /// </summary>
    /// <param name="id">New run ID.</param>
    /// <param name="action">Plan action.</param>
    /// <param name="context">Expected attempt identity.</param>
    /// <param name="journal">Incremental journal reader.</param>
    /// <returns>The controller exit code.</returns>
    private async Task<int> MonitorControllerAsync(string id, string action, RunContext context, Journal journal)
    {
        progress(action, $"Running · attempt {context.Attempt}", []);
        var running = Orchestrator.RunAsync(id, "live", action, null, journal, token, context, deadline);
        var seen = new List<Entry>();
        while (!running.IsCompleted)
        {
            await Task.WhenAny(running, Task.Delay(500));
            try
            {
                seen.AddRange(await Task.Run(journal.Read));
                progress(action, $"Running · attempt {context.Attempt}", seen.ToArray());
            }
            catch (Exception)
            {
                // Always await the controller even if a partial journal is unreadable.
            }
        }
        return await running;
    }

    /// <summary>
    /// Checks run boundaries and context before accepting a complete or partial journal.
    /// </summary>
    /// <param name="rows">Reloaded journal entries.</param>
    /// <param name="action">Plan action.</param>
    /// <param name="context">Expected attempt identity.</param>
    /// <param name="code">Observed exit code.</param>
    /// <returns>Whether these rows can be retained for this attempt.</returns>
    private static bool MatchesAttempt(Entry[] rows, string action, RunContext context, int code)
    {
        if (rows.Length == 0 || rows[0] is not { Job: "controller", State: "Running", Code: null, Ended: null } ||
            rows[0].Detail != action || !context.Matches(rows[0].Context))
        {
            return false;
        }

        if (rows.Any(row => row.Profile != "live") || rows.Skip(1).SkipLast(1).Any(row => row.Job == "controller"))
        {
            return false;
        }

        var last = rows[^1];
        return last is not { Job: "controller", Ended: not null } ||
               (context.Matches(last.Context) && last.Code == code && (code != 0 || Workflow.Succeeded(rows)));
    }
}
