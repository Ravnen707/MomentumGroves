using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using MomentumGroves.Batch.Configuration;
using MomentumGroves.BatchManager.Configuration;
using MomentumGroves.BatchManager.Models;
using MomentumGroves.BatchManager.Services;

namespace MomentumGroves.BatchManager.ViewModels;

internal sealed partial class DashboardModel : INotifyPropertyChanged
{
    private readonly Stopwatch elapsed = new();
    private readonly List<Entry> events = [];
    private TimeSpan? archivedDuration;
    private CancellationTokenSource? active;
    private int revision;
    private BackupItem? candidate;
    private bool practiceFilter;
    private const int PageSize = 10;
    private Workflow[] filtered = [];
    private string category = "All categories";

    public event PropertyChangedEventHandler? PropertyChanged;
    public bool Ready => active == null;
    public bool Busy => !Ready;
    public string Status { get; private set; } = "Ready";
    public string Duration => $"{archivedDuration ?? elapsed.Elapsed:hh\\:mm\\:ss}";
    public BackupItem[] History { get; private set; } = [];

    public bool CanRestore => Ready && ShowRestore && Candidate != null && History.Contains(Candidate);
    public BackupItem? Candidate
    {
        get => candidate;
        set
        {
            if (Ready && candidate != value)
            {
                candidate = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanRestore)));
            }
        }
    }

    private SavedRun[] allRuns = [];
    public SavedRun[] Runs { get; private set; } = [];
    public string Outcome { get; private set; } = "Pending";
    public string HistoryCaption => Selected?.Profile == "fault"
        ? "Shared practice backups · Local time" : "Local time · Newest first";
    public string ActionName { get; private set; } = "Run";
    public string Notice { get; private set; } = "";
    public string LogTitle { get; private set; } = "Execution log";
    public Entry[] Jobs { get; private set; } = [];
    public string Log { get; private set; } = "";
    public double Progress => 100.0 * Jobs.Count(j => j.DisplayState is "Successful" or "Failed" or "Skipped" or "Cancelled" or "Warnings" or "Timed out" or "Blocked") /
                              Math.Max(1, Jobs.Length);
    public string[] Categories { get; } = ["All categories", .. Workflow.Catalog.Select(w => w.Category).Distinct()];
    public Workflow[] Workflows { get; private set; } = [];
    public WorkflowPage[] Pages { get; private set; } = [];
    public int CurrentPage { get; private set; } = 1;
    public int PreviousPage => CurrentPage - 1;
    public int NextPage => CurrentPage + 1;
    public bool HasPrevious => CurrentPage > 1;
    public bool HasNext => CurrentPage < Pages.Length;
    public bool ShowPages => Pages.Length > 1;
    public bool ShowRestore => PageSelection?.IsRestore == true;

    public bool IsEmpty => Workflows.Length == 0;
    public bool CanReview => Ready && PageSelection != null;

    public bool Operational
    {
        get => !practiceFilter;
        set
        {
            if (value)
            {
                SelectEnvironment(false);
            }
        }
    }

    public bool Practice
    {
        get => practiceFilter;
        set
        {
            if (value)
            {
                SelectEnvironment(true);
            }
        }
    }

    /// <summary>
    /// Responds only to the newly checked button, ignoring the other button's uncheck event.
    /// </summary>
    private void SelectEnvironment(bool practice)
    {
        if (practiceFilter != practice)
        {
            practiceFilter = practice;
            if (!Workflow.Catalog.Any(w => w.IsPractice == practice && w.Category == category))
            {
                category = Categories[0];
            }
            ApplyFilters();
        }
    }

    // Clearing the ListBox during a page change must not reset the monitored workflow.
    public Workflow? PageSelection
    {
        get => Selected != null && Workflows.Contains(Selected) ? Selected : null;
        set
        {
            if (Ready && value != null && Selected != value && Workflows.Contains(value))
            {
                Selected = value;
                Prepare(value);
            }
        }
    }

    public Workflow? Selected { get; private set; }
    private string Profile => Selected?.Profile ?? throw new InvalidOperationException();

    public string Category
    {
        get => category;
        set
        {
            if (!Ready || value == category || !Categories.Contains(value))
            {
                return;
            }
            category = value;
            ApplyFilters();
        }
    }

    /// <summary>
    /// Filters the ordered catalog without changing the execution being monitored.
    /// </summary>
    private void ApplyFilters()
    {
        ShowOverview();
        filtered = Workflow.Catalog.Where(workflow => workflow.IsPractice == Practice &&
            (Category == Categories[0] || workflow.Category == Category)).ToArray();
        SetPage(1);
        if (Ready && PageSelection == null)
        {
            PageSelection = Workflows.FirstOrDefault();
        }
        Notify();
    }

    /// <summary>
    /// Changes only the visible rows, leaving selection and execution history intact.
    /// </summary>
    internal void Navigate(int page)
    {
        if (page < 1 || page > Pages.Length || page == CurrentPage)
        {
            return;
        }
        SetPage(page);
        Notify();
    }

    /// <summary>
    /// Slices the ordered category using one-based page numbers.
    /// </summary>
    private void SetPage(int page)
    {
        CurrentPage = page;
        Workflows = filtered.Skip((page - 1) * PageSize).Take(PageSize).ToArray();
        int count = (filtered.Length + PageSize - 1) / PageSize;
        Pages = Enumerable.Range(1, count).Select(number => new WorkflowPage(number, number == page)).ToArray();
        // Update the items before the dashboard refresh reapplies the visible selection.
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Workflows)));
    }

    /// <summary>
    /// Shows the intended stages immediately while loading only this workflow's previous logs.
    /// </summary>
    private void Prepare(Workflow workflow)
    {
        archivedDuration = null;
        elapsed.Reset();
        events.Clear();
        Jobs = workflow.Stages.Select(job => new Entry("", Profile, job, "Pending")).ToArray();
        Status = "Ready";
        Outcome = "Pending";
        ActionName = workflow.IsRestore ? "Verify restore" : "Run";
        LogTitle = "Last execution log";
        Log = "No previous execution for this workflow.";
        _ = RefreshAsync(true);
    }

    /// <summary>
    /// Starts on the first operational page without invoking a job.
    /// </summary>
    internal DashboardModel()
    {
        ApplyFilters();
        _ = LoadOverviewAsync();
    }

    /// <summary>
    /// Reads only new events and retains previously received diagnostics on a transient sharing error.
    /// </summary>
    /// <param name="journal">The incremental reader for this run.</param>
    /// <param name="id">The run identifier.</param>
    /// <param name="plan">The expected stage order.</param>
    /// <param name="token">Cancels a queued poll before it starts. Final reads always run.</param>
    /// <returns>The dashboard update task.</returns>
    private async Task ObserveAsync(Journal journal, string id, string[] plan, CancellationToken token)
    {
        try
        {
            var added = await Task.Run(journal.Read, token);
            if (added.Length > 0)
            {
                events.AddRange(added);
                Jobs = plan.Select(job => events.LastOrDefault(e => e.Job == job)
                    ?? new Entry(id, Profile, job, "Pending")).ToArray();
                ShowLog(id);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception)
        {
            Status = "Journal unavailable. Check access to the journal folder.";
        }
        Notify();
    }

    /// <summary>
    /// Converts journal timestamps to local time and preserves the internal job identifiers.
    /// </summary>
    private void ShowLog(string id)
    {
        var context = events.FirstOrDefault()?.Context;
        string header = context == null ? "Manual" :
            $"{context.Trigger} · chain {context.Chain} · attempt {context.Attempt} · schedule {context.Schedule ?? "—"}\n" +
            $"Prerequisites {string.Join(", ", context.Parents ?? [])} · retry of {context.RetryOf ?? "—"}";
        Log = $"{id} · {header}\n" + string.Join("\n", events.AsEnumerable().Reverse().Select(e =>
            $"{e.Started?.ToLocalTime():G} → {e.Ended?.ToLocalTime():G}   {e.Elapsed}   {e.Job}   {e.DisplayState}   {e.Code}   {e.Message}{e.Report}"));
    }

    /// <summary>
    /// Runs one controller at a time and drains its final events before restoring controls.
    /// </summary>
    /// <param name="action">The requested Ansible action for the visible workflow.</param>
    /// <returns>Completion of the run and its history refresh.</returns>
    internal async Task RunAsync(string action, Schedule? schedule = null, string? retry = null)
    {
        if (!Ready || PageSelection is not { } workflow)
        {
            return;
        }
        var plan = SelectStages(workflow, action);
        if (plan.Length == 0)
        {
            return;
        }
        bool chained = workflow.IsLive && !workflow.IsRestore && action == workflow.RunAction;
        if (chained && !Planner.Available)
        {
            Status = PlanningStatus;
            Notify();
            return;
        }
        revision++;
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(41));
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        active = lifetime;
        string id = Guid.NewGuid().ToString("N");
        string profile = Profile;
        var started = DateTimeOffset.UtcNow;
        archivedDuration = null;
        int exitCode = 70;
        bool probing = action == workflow.ProbeAction;
        var journal = new Journal(id, probing);
        var selectedBackup = Candidate;
        BeginRun(workflow, action, probing, plan, id, profile);
        try
        {
            if (chained)
            {
                exitCode = await RunChainAsync(action, schedule, retry, lifetime.Token, deadline.Token);
            }
            else
            {
                exitCode = await MonitorAsync(journal, id, profile, plan, action, lifetime.Token);
            }
            Complete(deadline.IsCancellationRequested && exitCode != 0 ? 77 : exitCode);
        }
        catch (Exception)
        {
            Outcome = deadline.IsCancellationRequested ? "Timed out" : lifetime.IsCancellationRequested ? "Cancelled" : "Failed";
            Status = lifetime.IsCancellationRequested ? "Interrupted. Verify history before retrying."
                : "Launch failed. Check the Rider build, .NET 10, batch.local.json and WSL distribution.";
        }
        finally
        {
            elapsed.Stop();
            if (events.Count == 0 && !probing && !chained)
            {
                await RecordFailureAsync(journal, id, profile, action, started, lifetime.IsCancellationRequested ? 76 : exitCode);
            }
            FinishStages();
            await CompleteOverviewAsync(workflow, action, journal);
            if (schedule != null)
            {
                SaveOutcome(schedule);
            }
            await RestoreSelectionAsync(workflow, probing, selectedBackup);
        }
    }

    /// <summary>
    /// Selects only stages allowed by the workflow and current restore selection.
    /// </summary>
    /// <param name="workflow">Selected workflow.</param>
    /// <param name="action">Requested workflow action.</param>
    /// <returns>The ordered stages or an empty array for an unavailable action.</returns>
    private string[] SelectStages(Workflow workflow, string action)
    {
        return action switch
        {
            _ when action == workflow.ProbeAction => workflow.Prerequisites,
            _ when action == workflow.Operation => workflow.Stages,
            "check" when workflow.CanCheckIntegrity => Workflow.IntegrityStages,
            "restore" when CanRestore => workflow.Stages,
            "backup" when workflow.RunAction == "backup" => workflow.Stages,
            _ => []
        };
    }

    /// <summary>
    /// Initializes the execution display before handing control to the controller.
    /// </summary>
    /// <param name="workflow">Selected workflow.</param>
    /// <param name="action">Requested workflow action.</param>
    /// <param name="probing">Whether this is prerequisite validation.</param>
    /// <param name="plan">Expected stages.</param>
    /// <param name="id">Run ID.</param>
    /// <param name="profile">Chosen environment.</param>
    private void BeginRun(Workflow workflow, string action, bool probing, string[] plan, string id, string profile)
    {
        events.Clear();
        ActionName = probing ? "Validate" : workflow.IsRestore ? "Verify restore" : action == "check" ? "Check integrity" : "Run";
        LogTitle = "Execution log";
        Outcome = "Running";
        Notice = "";
        allRuns = [];
        Jobs = plan.Select(job => new Entry(id, profile, job, "Pending")).ToArray();
        Log = id;
        Status = "Running";
        elapsed.Restart();
        Notify();
    }

    /// <summary>
    /// Tracks dependency execution and replaces the display with the final attempt.
    /// </summary>
    /// <param name="action">Requested workflow action.</param>
    /// <param name="schedule">Optional scheduled dispatch.</param>
    /// <param name="retry">Original run for a retry.</param>
    /// <param name="token">Cooperative cancellation.</param>
    /// <param name="deadline">Chain time limit.</param>
    /// <returns>Exit code of the final attempt.</returns>
    private async Task<int> RunChainAsync(string action, Schedule? schedule, string? retry, CancellationToken token,
        CancellationToken deadline)
    {
        string trigger = schedule != null ? "Scheduled" : retry != null ? "Manual retry" : "Manual";
        ActionName = trigger;
        chainStates.Clear();
        var chain = new ExecutionChain(Planner.Current, action, trigger, schedule?.Id, retry, Track, token, deadline);
        var result = await chain.RunAsync();
        events.Clear();
        events.AddRange(result.Events);
        ShowLog(result.Id);
        return result.Code;
    }

    /// <summary>
    /// Refreshes history and keeps the selected backup only when the view remains current.
    /// </summary>
    /// <param name="workflow">Selected workflow.</param>
    /// <param name="probing">Whether this is prerequisite validation.</param>
    /// <param name="selectedBackup">Backup selected before validation.</param>
    /// <returns>The history refresh task.</returns>
    private async Task RestoreSelectionAsync(Workflow workflow, bool probing, BackupItem? selectedBackup)
    {
        active = null;
        if (workflow.IsPractice != Practice && Workflows.Length > 0)
        {
            PageSelection = Workflows[0];
        }
        Notify();
        int refresh = revision + 1;
        if (Selected == workflow)
        {
            await RefreshAsync();
        }
        if (probing && revision == refresh && Selected == workflow && Ready &&
            Candidate == null && selectedBackup != null && History.Contains(selectedBackup))
        {
            Candidate = selectedBackup;
            Notify();
        }
    }

    /// <summary>
    /// Persists a fallback diagnostic when the controller supplied no journal entries, even after cancellation.
    /// </summary>
    /// <param name="journal">The journal for this execution.</param>
    /// <param name="id">The identifier displayed with the failure.</param>
    /// <param name="profile">The selected workflow profile.</param>
    /// <param name="action">The exact requested action, including separate integrity checks.</param>
    /// <param name="started">The start time of the attempted launch.</param>
    /// <param name="code">The failure or cancellation code.</param>
    /// <returns>Completion of the journal write attempt.</returns>
    private async Task RecordFailureAsync(Journal journal, string id, string profile, string action, DateTimeOffset started, int code)
    {
        string message = Status;
        Log = $"{id}\n{message}";
        try
        {
            await Task.Run(() => journal.RecordLaunchFailure(profile, started, code, message, action), CancellationToken.None);
        }
        catch (Exception)
        {
            Log += "\nCannot save launch failure. Check workspace access.";
        }
    }

    /// <summary>
    /// Stops periodic reads on cancellation but waits for controller shutdown and drains its final journal.
    /// </summary>
    /// <param name="journal">The incremental reader for this run.</param>
    /// <param name="id">The run identifier.</param>
    /// <param name="profile">The selected backup profile.</param>
    /// <param name="plan">The ordered stages displayed by the dashboard.</param>
    /// <param name="action">The requested Ansible action for the visible workflow.</param>
    /// <param name="token">Cancels launch, polling and the controller request.</param>
    /// <returns>The controller exit code.</returns>
    private async Task<int> MonitorAsync(Journal journal, string id, string profile, string[] plan, string action, CancellationToken token)
    {
        string? backup = Selected?.IsRestore == true ? Candidate?.Filename : null;
        var running = Task.Run(() => Orchestrator.RunAsync(id, profile, action, backup, journal, token), token);
        try
        {
            while (!running.IsCompleted && !token.IsCancellationRequested)
            {
                await Task.WhenAny(running, Task.Delay(500, token));
                await ObserveAsync(journal, id, plan, token);
            }
            return await running;
        }
        finally
        {
            await ObserveAsync(journal, id, plan, CancellationToken.None);
        }
    }

    /// <summary>
    /// Uses the first failed business stage ahead of the generic controller error.
    /// </summary>
    private void Complete(int code)
    {
        var failure = Jobs.FirstOrDefault(e => e.State == "Failed");
        Outcome = Workflow.Outcome(code, events, Jobs);
        Status = Outcome switch
        {
            "Warnings" => "Completed with warnings. Review the assessment in the execution log.",
            "Timed out" => "Time limit exceeded. Review the last stage and publication history.",
            "Blocked" => events.Last().Detail,
            "Successful" when ActionName == "Verify restore" => "Isolated restore verified and closed.",
            "Successful" when ActionName == "Validate" => "Prerequisites passed. No job was run.",
            "Successful" when Selected?.Operation is string operation => Jobs.First(j => j.Job == operation).Detail,
            "Successful" => ActionName == "Check integrity" ? "Saved backups passed validation." : "Backup completed.",
            "Cancelled" when ActionName == "Validate" => "Prerequisite check cancelled or timed out.",
            "Cancelled" when Selected?.Operation != null => "Cancelled or timed out. Review the last completed stage.",
            "Cancelled" => "Cancelled or timed out. Check backup history before retrying.",
            _ when failure != null => $"{failure.Label} · {failure.Message}",
            _ when code == 75 => "Category busy. Wait for the active run or check folder permissions.",
            _ when events.Count == 0 && ActionName == "Validate" => "No prerequisite result. Check WSL, Python 3 and /dev/shm access.",
            _ when events.Count == 0 => $"No journal (exit {code}). Check WSL, Python 3 and Distribution in batch.local.json.",
            _ => events.LastOrDefault(e => e.Job == "controller" && e.State == "Failed")?.Message
                ?? $"Incomplete result (exit {code}). Check the execution log."
        };
    }

    /// <summary>
    /// Keeps completed work intact when cancellation interrupts a later stage.
    /// </summary>
    private void FinishStages()
    {
        Jobs = Jobs.Select(j => j.State switch
        {
            "Pending" when Outcome == "Blocked" => j with { State = "Blocked" },
            "Pending" => j with { State = "Skipped" },
            "Running" when Outcome == "Timed out" => j with { State = "Timed out", Detail = "Time limit exceeded" },
            "Running" when Outcome == "Cancelled" => j with { State = "Cancelled", Detail = "Stopped before completion" },
            "Running" => j with { State = "Failed", Detail = "Interrupted or missing result" },
            _ => j
        }).ToArray();
    }

    /// <summary>
    /// Signals the controller, which first gives Windows jobs a chance to stop cooperatively.
    /// </summary>
    internal void Cancel()
    {
        if (active == null)
        {
            return;
        }
        active.Cancel();
        Status = "Cancelling. Waiting for the controller.";
        Notify();
    }

    /// <summary>
    /// Loads a previous run without allowing stale reads to replace a newer execution.
    /// </summary>
    /// <param name="saved">The archived run selected while the dashboard is idle.</param>
    /// <returns>The journal read and dashboard update task.</returns>
    internal async Task ReviewAsync(SavedRun saved)
    {
        if (!CanReview)
        {
            return;
        }
        int version = ++revision;
        try
        {
            // Archive reads belong to the selected revision, independent of any subsequent backup.
            var entries = await Task.Run(new Journal(saved.Id).Read, CancellationToken.None);
            if (version != revision)
            {
                return;
            }
            if (entries.Length == 0 || entries.Any(e => e.Profile != Profile) || Workflow.HistoryKey(entries[0].Detail) != Selected?.RunAction)
            {
                throw new InvalidDataException();
            }
            events.Clear();
            events.AddRange(entries);
            ActionName = entries[0].Context?.Trigger ?? (entries[0].Detail == "restore" ? "Verify restore" :
                entries[0].Detail == "check" || entries.Any(e => e.Job == "history") ? "Check integrity" : "Run");
            LogTitle = "Archived execution";
            Jobs = entries.Where(e => e.Job != "controller").GroupBy(e => e.Job).Select(g => g.Last()).ToArray();
            ShowLog(saved.Id);
            elapsed.Reset();
            archivedDuration = TimeSpan.FromSeconds(entries.LastOrDefault(e => e.Job == "controller")?.Seconds ?? 0);
            var controller = entries.LastOrDefault(e => e.Job == "controller");
            if (controller?.Code is int code)
            {
                Complete(code);
                FinishStages();
            }
            else
            {
                Outcome = "Pending";
                Status = "No final result. This run may still be active or interrupted.";
            }
        }
        catch (Exception)
        {
            if (version == revision)
            {
                Notice = "Cannot read this execution. Check journal access.";
            }
        }
        Notify();
    }

    /// <summary>
    /// Opens a checked location without executing any database operations.
    /// </summary>
    /// <param name="workflow">The workflow whose folder the user requested.</param>
    /// <returns>The folder launch task.</returns>
    internal async Task OpenAsync(Workflow workflow)
    {
        if (!Ready || !workflow.HasFolder || !Workflows.Contains(workflow))
        {
            return;
        }
        bool practice = !workflow.IsLive;
        try
        {
            await Task.Run(() =>
            {
                using var guard = new DirectoryGuard();
                bool export = workflow.Operation == "export";
                string path = export ? Store.ExportDirectory(Layout.Checkout) : Store.Category(Layout.Checkout, practice);
                guard.Pin(path, create: !export);
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }, CancellationToken.None);
        }
        catch (Exception)
        {
            Notice = "Cannot open folder. Check local configuration and permissions.";
            Notify();
        }
    }

    /// <summary>
    /// Enumerates history off the dispatcher and rejects results from obsolete profile selections.
    /// </summary>
    /// <param name="preview">Whether to display the latest journal for the selected profile.</param>
    /// <returns>The history and optional journal refresh task.</returns>
    private async Task RefreshAsync(bool preview = false)
    {
        int version = ++revision;
        if (Selected == null)
        {
            return;
        }
        bool practice = !Selected.IsLive;
        var workflow = Selected;
        string profile = Profile;
        Notice = "";
        Candidate = null;
        History = [];
        allRuns = [];
        Notify();
        SavedRun[] runs = [];
        try
        {
            // History must refresh even after cancellation. Revision checks discard obsolete results.
            runs = await Task.Run(() => Journal.List(profile, workflow.RunAction), CancellationToken.None);
            if (version != revision)
            {
                return;
            }
            if (preview && runs.Length > 0)
            {
                var last = await Task.Run(new Journal(runs[0].Id).Read, CancellationToken.None);
                if (version != revision)
                {
                    return;
                }
                events.AddRange(last.Where(e => e.Profile == profile));
                LogTitle = "Last execution log";
                ShowLog(runs[0].Id);
            }
            var files = await Task.Run(() =>
            {
                using var guard = new DirectoryGuard();
                string path = Store.Category(Layout.Checkout, practice);
                guard.Pin(path, false);
                guard.Pin(Store.Registry(path, practice), false);
                return Store.History(path, practice).Select((name, i) => BackupItem.Describe(path, name, i)).ToArray();
            }, CancellationToken.None);
            if (version == revision)
            {
                History = files;
                allRuns = runs;
            }
        }
        catch (Exception)
        {
            if (version == revision)
            {
                allRuns = runs;
                Notice = "History unavailable. Check workspace, category settings and folder permissions.";
            }
        }
        Notify();
    }

    /// <summary>
    /// Refreshes the dependent dashboard bindings together.
    /// </summary>
    private void Notify()
    {
        var visible = FilteredRuns;
        if (!Runs.SequenceEqual(visible))
        {
            Runs = visible;
        }
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}
