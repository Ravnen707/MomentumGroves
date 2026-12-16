using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using MomentumGroves.Batch.Configuration;
using MomentumGroves.BatchManager.Configuration;
using MomentumGroves.BatchManager.Models;
using MomentumGroves.BatchManager.Services;

namespace MomentumGroves.BatchManager.ViewModels;

internal sealed class DashboardModel : INotifyPropertyChanged
{
    private readonly Stopwatch elapsed = new();
    private readonly List<Entry> events = [];
    private TimeSpan? archivedDuration;
    private CancellationTokenSource? active;
    private int revision;
    private Workflow selected = Workflow.Catalog.Single(item => item.Profile == "practice");
    private string category = "All categories";

    public event PropertyChangedEventHandler? PropertyChanged;
    public bool Ready => active == null;
    public bool Busy => !Ready;
    public string Status { get; private set; } = "Ready";
    public string Duration => $"{archivedDuration ?? elapsed.Elapsed:hh\\:mm\\:ss}";
    public BackupItem[] History { get; private set; } = [];
    public SavedRun[] Runs { get; private set; } = [];
    public string Outcome { get; private set; } = "Pending";
    public string HistoryCaption => Selected.Profile == "fault"
        ? "Shared practice backups · Local time" : "Local time · Newest first";
    public string ActionName { get; private set; } = "Run";
    public string Notice { get; private set; } = "";
    public string LogTitle { get; private set; } = "Execution log";
    public Entry[] Jobs { get; private set; } = [];
    public string Log { get; private set; } = "";
    public double Progress => 100.0 * Jobs.Count(j => j.DisplayState is "Successful" or "Failed" or "Skipped" or "Cancelled") /
                              Math.Max(1, Jobs.Length);
    public string[] Categories { get; } = ["All categories", .. Workflow.Catalog.Select(w => w.Category).Distinct()];
    public Workflow[] Workflows { get; private set; } = Workflow.Catalog;
    private string Profile => Selected.Profile;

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
            Workflows = value == Categories[0] ? Workflow.Catalog : Workflow.Catalog.Where(w => w.Category == value).ToArray();
            if (!Workflows.Contains(Selected))
            {
                Selected = Workflows[0];
            }
            Notify();
        }
    }

    public Workflow Selected
    {
        get => selected;
        set
        {
            if (Ready && value != null && selected != value && Workflows.Contains(value))
            {
                selected = value;
                Prepare();
            }
        }
    }

    /// <summary>
    /// Shows the intended stages immediately while loading only this workflow's previous logs.
    /// </summary>
    private void Prepare()
    {
        archivedDuration = null;
        elapsed.Reset();
        events.Clear();
        Jobs = Selected.Stages.Select(job => new Entry("", Profile, job, "Pending")).ToArray();
        Status = "Ready";
        Outcome = "Pending";
        ActionName = "Run";
        LogTitle = "Execution log";
        Log = "No previous execution for this workflow.";
        _ = RefreshAsync(true);
    }

    /// <summary>
    /// Loads the isolated practice profile without blocking window creation.
    /// </summary>
    internal DashboardModel()
    {
        Prepare();
    }

    /// <summary>
    /// Reads only new events and retains previously received diagnostics on a transient sharing error.
    /// </summary>
    private async Task ObserveAsync(Journal journal, string id, string[] plan)
    {
        try
        {
            var added = await Task.Run(journal.Read);
            if (added.Length > 0)
            {
                events.AddRange(added);
                Jobs = plan.Select(job => events.LastOrDefault(e => e.Job == job)
                    ?? new Entry(id, Profile, job, "Pending")).ToArray();
                ShowLog(id);
            }
        }
        catch (Exception)
        {
            Status = "Journal unavailable. Check access to the Ansible practice folder.";
        }
        Notify();
    }

    /// <summary>
    /// Converts journal timestamps to local time and preserves the internal job identifiers.
    /// </summary>
    private void ShowLog(string id)
    {
        Log = $"{id}\n" + string.Join("\n", events.AsEnumerable().Reverse().Select(e =>
            $"{(e.Ended ?? e.Started)?.ToLocalTime():G}   {e.Job}   {e.DisplayState}   {e.Code}   {e.Message}"));
    }

    /// <summary>
    /// Runs one controller at a time and drains its final events before restoring controls.
    /// </summary>
    internal async Task RunAsync(bool check)
    {
        if (!Ready || (check && !Selected.CanValidate))
        {
            return;
        }
        revision++;
        using var lifetime = new CancellationTokenSource(TimeSpan.FromMinutes(41));
        active = lifetime;
        string id = Guid.NewGuid().ToString("N");
        string profile = Profile;
        var started = DateTimeOffset.UtcNow;
        archivedDuration = null;
        int exitCode = 70;
        var journal = new Journal(id);
        events.Clear();
        string[] plan = check ? Workflow.ValidationStages : Selected.Stages;
        ActionName = check ? "Validate" : "Run";
        LogTitle = "Execution log";
        Outcome = "Running";
        Notice = "";
        Runs = [];
        Jobs = plan.Select(job => new Entry(id, profile, job, "Pending")).ToArray();
        Log = id;
        Status = "Running";
        elapsed.Restart();
        Notify();
        try
        {
            var running = Task.Run(() => Orchestrator.RunAsync(id, profile, check, lifetime.Token));
            while (!running.IsCompleted)
            {
                await Task.WhenAny(running, Task.Delay(500));
                await ObserveAsync(journal, id, plan);
            }
            exitCode = await running;
            await ObserveAsync(journal, id, plan);
            Complete(exitCode);
        }
        catch (Exception)
        {
            Outcome = lifetime.IsCancellationRequested ? "Cancelled" : "Failed";
            Status = lifetime.IsCancellationRequested ? "Interrupted. Verify history before retrying."
                : "Launch failed. Check MG_WORKSPACE, .NET 10, Batch output and WSL distribution.";
        }
        finally
        {
            elapsed.Stop();
            if (events.Count == 0)
            {
                string message = Status;
                Log = $"{id}\n{message}";
                try
                {
                    await Task.Run(() => journal.RecordLaunchFailure(profile, started,
                        lifetime.IsCancellationRequested ? 76 : exitCode, message));
                }
                catch (Exception)
                {
                    Log += "\nCannot save launch failure. Check workspace access.";
                }
            }
            FinishStages();
            active = null;
            Notify();
            await RefreshAsync();
        }
    }

    /// <summary>
    /// Uses the first failed business stage ahead of the generic controller error.
    /// </summary>
    private void Complete(int code)
    {
        var failure = Jobs.FirstOrDefault(e => e.State == "Failed");
        Outcome = code == 76 || failure?.Code == 76 ? "Cancelled"
            : code == 0 && Jobs.Length > 0 && Jobs.All(j => j.State == "Successful") ? "Successful" : "Failed";
        Status = Outcome switch
        {
            "Successful" => ActionName == "Validate" ? "Saved backups passed validation." : "Backup completed.",
            "Cancelled" => "Cancelled or timed out. Check backup history before retrying.",
            _ when failure != null => $"{failure.Label} · {failure.Message}",
            _ when code == 75 => "Category busy. Wait for the active run or check folder permissions.",
            _ when events.Count == 0 => $"No journal (exit {code}). Check WSL and Python.",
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
            "Pending" => j with { State = "Skipped" },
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
    internal async Task ReviewAsync(SavedRun saved)
    {
        if (!Ready)
        {
            return;
        }
        int version = ++revision;
        try
        {
            var entries = await Task.Run(new Journal(saved.Id).Read);
            if (version != revision)
            {
                return;
            }
            if (entries.Length == 0 || entries.Any(e => e.Profile != Profile))
            {
                throw new InvalidDataException();
            }
            events.Clear();
            events.AddRange(entries);
            ActionName = entries[0].Detail == "check" || entries.Any(e => e.Job == "history") ? "Validate" : "Run";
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
    internal async Task OpenAsync(Workflow workflow)
    {
        if (!Ready || !workflow.HasFolder)
        {
            return;
        }
        bool practice = !workflow.IsLive;
        try
        {
            await Task.Run(() =>
            {
                using var guard = new DirectoryGuard();
                string path = Store.Category(Layout.Checkout, practice);
                guard.Pin(path);
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            });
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
    private async Task RefreshAsync(bool preview = false)
    {
        int version = ++revision;
        bool practice = !Selected.IsLive;
        string profile = Profile;
        Notice = "";
        History = [];
        Runs = [];
        Notify();
        SavedRun[] runs = [];
        try
        {
            runs = await Task.Run(() => Journal.List(profile));
            if (version != revision)
            {
                return;
            }
            if (preview && runs.Length > 0)
            {
                var last = await Task.Run(new Journal(runs[0].Id).Read);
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
            });
            if (version == revision)
            {
                History = files;
                Runs = runs;
            }
        }
        catch (Exception)
        {
            if (version == revision)
            {
                Runs = runs;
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
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}
