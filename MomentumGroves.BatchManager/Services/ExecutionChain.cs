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
    private async Task<Attempt> RunNodeAsync(string action)
    {
        var policy = plan.For(action);
        var parents = policy.Requires.Select(a => finished[a].Id).ToArray();
        var failed = policy.Requires.Where(a => !finished[a].Passed).ToArray();
        string? retry = action == root ? original : null;
        for (int number = 1; ; number++)
        {
            var context = new RunContext(chain, trigger, parents, retry, number, schedule);
            var result = await ExecuteAsync(action, context, failed);
            if (!Plan.Repeatable(action) || number > policy.Retries || result.Code is 0 or 70 or 76 or 77 ||
                result.Events.LastOrDefault() is not { Job: "controller", State: "Failed", Ended: not null } ||
                result.Events.ElementAtOrDefault(^2) is not { Job: "report", State: "Failed", Code: 1, Ended: not null } ||
                !result.Events.Any(e => e.Code == 65 && e.State == "Failed" &&
                    (e.Job == action || e.Job == "probe-" + action)))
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
    /// Allocate a new journal for each attempt, including blocked and cancelled nodes.
    /// </summary>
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
                code = await running;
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
            if (rows.Length == 0 || rows[0] is not { Job: "controller", State: "Running", Code: null, Ended: null } ||
                rows[0].Detail != action || rows.Any(row => row.Profile != "live") ||
                !context.Matches(rows[0].Context) || rows.Skip(1).SkipLast(1).Any(row => row.Job == "controller") ||
                (rows[^1] is { Job: "controller", Ended: not null } &&
                    (!context.Matches(rows[^1].Context) || rows[^1].Code != code ||
                     (code == 0 && !Workflow.Succeeded(rows)))))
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
        progress(action, result.Passed ? (rows.Any(e => e.DisplayState == "Warnings") ? "Warnings" : "Successful") :
            rows[^1].DisplayState == "Successful" ? "Failed" : rows[^1].DisplayState, rows);
        return result;
    }
}
