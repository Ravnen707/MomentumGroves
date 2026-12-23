using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using MomentumGroves.BatchManager.ViewModels;
using MomentumGroves.BatchManager.Models;

namespace MomentumGroves.BatchManager.Views;

public partial class Dashboard : Window
{
    /// <summary>
    /// Dispatch due schedules only outside modal dialogs.
    /// </summary>
    private async void Tick(object? sender, EventArgs args)
    {
        await model.TickAsync(OwnedWindows.Count != 0);
    }

    /// <summary>
    /// Edit disabled schedules and workflow rules while idle.
    /// </summary>
    private void PlanWork(object sender, RoutedEventArgs args)
    {
        if (model.Ready && model.Planner.Available)
        {
            new Planning(this, new PlanEditor(model.Planner)).ShowDialog();
            model.RefreshControls();
        }
    }

    /// <summary>
    /// Apply filters to the selected workflow's execution history.
    /// </summary>
    private void FilterHistory(object sender, RoutedEventArgs args)
    {
        model.RefreshControls();
    }

    /// <summary>
    /// Authorize a separate linked chain after reviewing a failed read-only operation.
    /// </summary>
    private async void Retry(object sender, RoutedEventArgs args)
    {
        if (SavedRuns.SelectedItem is not SavedRun run || !model.CanRetry(run))
        {
            MessageBox.Show(this, "Select a failed read-only workflow without publishing prerequisites. Review publication history before starting any new write.", "Retry unavailable");
            return;
        }
        if (new Confirmation(this, "Retry live workflow?", run.Title + "\n" + model.Planner.Current.Describe(run.Action), "Retry").ShowDialog() == true)
        {
            await model.RunAsync(run.Action, retry: run.Id);
        }
    }

    private readonly DashboardModel model = new();
    private readonly System.Windows.Threading.DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(10) };

    /// <summary>
    /// Connects the dashboard to its independent workflow model.
    /// </summary>
    public Dashboard()
    {
        InitializeComponent();
        DataContext = model;
        UpdateThemeButton(true);
        timer.Tick += Tick;
        timer.Start();
        Closed += (_, _) =>
        {
            timer.Stop();
            model.Planner.Dispose();
        };
    }

    /// <summary>
    /// Passes the requested workflow page to the dashboard model.
    /// </summary>
    private void NavigatePage(object sender, RoutedEventArgs args)
    {
        if (sender is Button { Tag: int page })
        {
            model.Navigate(page);
        }
    }

    /// <summary>
    /// Switches application resources without changing selection or execution state.
    /// </summary>
    private void ToggleTheme(object sender, RoutedEventArgs e)
    {
        UpdateThemeButton(((App)Application.Current).ToggleTheme());
    }

    /// <summary>
    /// Shows the destination theme and exposes the same action to assistive technology.
    /// </summary>
    private void UpdateThemeButton(bool saved)
    {
        bool dark = ((App)Application.Current).IsDark;
        ThemeIcon.Data = Geometry.Parse(dark
            ? "M12,7 A5,5 0 1 1 12,17 A5,5 0 1 1 12,7 Z M12,1 V4 M12,20 V23 M1,12 H4 M20,12 H23 M4,4 L6,6 M18,18 L20,20 M4,20 L6,18 M18,6 L20,4"
            : "M20,15 A10,10 0 1 1 9,3 A9,9 0 0 0 20,15 Z");
        string action = dark ? "Switch to light theme" : "Switch to dark theme";
        ThemeButton.ToolTip = saved ? action : action + " · Preference could not be saved.";
        AutomationProperties.SetName(ThemeButton, action);
    }

    /// <summary>
    /// Confirms live retention before submitting a manual request.
    /// </summary>
    private async void Backup(object sender, RoutedEventArgs args)
    {
        var workflow = (Workflow)((Button)sender).DataContext;
        model.PageSelection = workflow;
        if (workflow.IsRestore || model.PageSelection != workflow || !model.Ready)
        {
            return;
        }
        if (workflow.Operation != null)
        {
            string question = workflow.Operation switch
            {
                "audit" => "Inspect live database security metadata in a read-only transaction?",
                "health" => "Check live service availability, database access and local storage?",
                "integrity" => "Inspect live records in a read-only transaction?",
                "export" => "Write personal data to unencrypted CSV files in the configured private export directory?",
                _ => throw new InvalidOperationException()
            };
            if (new Confirmation(this, workflow.Name, question + "\n" + model.Planner.Current.Describe(workflow.RunAction), "Run").ShowDialog() == true)
            {
                await model.RunAsync(workflow.RunAction);
            }
            return;
        }
        if (!workflow.IsLive || new Confirmation(this, "Confirm live backup",
                "Read live Supabase data?\n" + model.Planner.Current.Describe("backup"),
                "Run live backup").ShowDialog() == true)
        {
            await model.RunAsync("backup");
        }
    }

    /// <summary>
    /// Confirms use of a saved live snapshot without requesting database credentials.
    /// </summary>
    private async void VerifyRestore(object sender, RoutedEventArgs args)
    {
        if (model.CanRestore && model.PageSelection is { } selected && (!selected.IsLive || new Confirmation(this, "Confirm restore verification",
                "Verify this saved backup in isolated memory? Production is never contacted.",
                "Verify restore").ShowDialog() == true))
        {
            await model.RunAsync("restore");
        }
    }

    /// <summary>
    /// Requests read-only checks through the orchestration service.
    /// </summary>
    private async void Validate(object sender, RoutedEventArgs args)
    {
        var workflow = (Workflow)((Button)sender).DataContext;
        model.PageSelection = workflow;
        if (model.PageSelection != workflow || !model.Ready)
        {
            return;
        }
        if (!workflow.IsLive || new Confirmation(this, "Confirm live prerequisite check",
                workflow.Operation != null ? $"Check prerequisites for {workflow.Name} without processing application data?" :
                workflow.IsRestore ? "Check access to the selected local backup without restoring it?"
                    : "Check Supabase connectivity and read permissions without copying any data?",
                "Validate").ShowDialog() == true)
        {
            await model.RunAsync(workflow.ProbeAction);
        }
    }

    /// <summary>
    /// Keeps the existing saved-backup check separate from job prerequisites.
    /// </summary>
    private async void CheckIntegrity(object sender, RoutedEventArgs args)
    {
        if (model.PageSelection is { CanCheckIntegrity: true } workflow &&
            (!workflow.IsLive || new Confirmation(this, "Confirm integrity check",
                "Reconcile interrupted publications and verify saved live backups?", "Check integrity").ShowDialog() == true))
        {
            await model.RunAsync("check");
        }
    }

    /// <summary>
    /// Delegates folder navigation to the selected profile.
    /// </summary>
    private async void OpenFolder(object sender, RoutedEventArgs args)
    {
        await model.OpenAsync((Workflow)((Button)sender).DataContext);
    }

    /// <summary>
    /// Sends the same cooperative stop signal as window closure.
    /// </summary>
    private void Cancel(object sender, RoutedEventArgs args)
    {
        model.Cancel();
    }

    /// <summary>
    /// Opens the selected archived execution without rerunning its tasks.
    /// </summary>
    private async void Review(object sender, RoutedEventArgs args)
    {
        if (SavedRuns.SelectedItem is SavedRun run)
        {
            await model.ReviewAsync(run);
        }
    }

    /// <summary>
    /// Keeps the monitor attached during normal workflow completion.
    /// </summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!model.Ready)
        {
            e.Cancel = true;
            if (new Confirmation(this, "Workflow in progress",
                    "Cancel this workflow? Close the window once cancellation finishes.",
                    "Cancel workflow").ShowDialog() == true)
            {
                model.Cancel();
            }
        }
    }
}
