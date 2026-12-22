using System.Windows;
using System.Windows.Controls;
using MomentumGroves.BatchManager.Models;
using MomentumGroves.BatchManager.ViewModels;

namespace MomentumGroves.BatchManager.Views;

public partial class Planning : Window
{
    private readonly PlanEditor editor;
    private Workflow TargetWorkflow => (Workflow)Target.SelectedItem;

    /// <summary>
    /// Initialize controls with persisted settings without enabling any schedule.
    /// </summary>
    internal Planning(Window owner, PlanEditor model)
    {
        editor = model;
        Owner = owner;
        InitializeComponent();
        Frequency.ItemsSource = Plan.Frequencies;
        Frequency.SelectedIndex = 0;
        Start.SelectedDate = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Schedule.Zone).Date;
        Rows.ItemsSource = editor.Plan.Schedules;
        Target.ItemsSource = Plan.Targets;
        Target.SelectedIndex = 0;
    }

    /// <summary>
    /// Show the selected workflow's saved direct and transitive prerequisites.
    /// </summary>
    private void LoadPolicy(object sender, SelectionChangedEventArgs args)
    {
        ShowPolicy();
    }

    /// <summary>
    /// Reset editors to the saved policy after switching workflows.
    /// </summary>
    private void ShowPolicy()
    {
        string action = TargetWorkflow.RunAction;
        var policy = editor.Plan.For(action);
        Parents.ItemsSource = Plan.Targets.Where(w => w != TargetWorkflow).ToArray();
        foreach (var parent in Plan.Targets.Where(w => policy.Requires.Contains(w.RunAction)))
        {
            Parents.SelectedItems.Add(parent);
        }
        Retries.IsEnabled = Plan.Repeatable(action);
        Retries.Text = policy.Retries.ToString();
        Delay.Text = policy.DelaySeconds.ToString();
        Graph.Text = editor.Plan.Describe(action);
    }

    /// <summary>
    /// Populate the edit form without changing the saved occurrence.
    /// </summary>
    private void LoadRow(object sender, SelectionChangedEventArgs args)
    {
        if (Rows.SelectedItem is Schedule row)
        {
            Target.SelectedItem = Plan.Targets.Single(w => w.RunAction == row.Action);
            Frequency.SelectedItem = row.Frequency;
            Start.SelectedDate = row.Start.ToDateTime(TimeOnly.MinValue);
            Time.Text = row.Time.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// Display only safe configuration diagnostics.
    /// </summary>
    private void Save(Action change)
    {
        try
        {
            change();
            Rows.ItemsSource = editor.Plan.Schedules;
            ShowPolicy();
            Feedback.Text = "Saved. Review schedule status above.";
        }
        catch (Exception)
        {
            Feedback.Text = "Cannot save. Check cycles, retry limits, future Copenhagen time and local write access.";
        }
    }

    /// <summary>
    /// Add a separate disabled schedule.
    /// </summary>
    private void Add(object sender, RoutedEventArgs args)
    {
        Save(() => editor.Edit(null, TargetWorkflow.RunAction, (string)Frequency.SelectedItem, Start.SelectedDate, Time.Text));
    }

    /// <summary>
    /// Replace the selected schedule and clear approval.
    /// </summary>
    private void Update(object sender, RoutedEventArgs args)
    {
        if (Rows.SelectedItem is Schedule row)
        {
            Save(() => editor.Edit(row, TargetWorkflow.RunAction, (string)Frequency.SelectedItem, Start.SelectedDate, Time.Text));
        }
    }

    /// <summary>
    /// Require approval of the persisted live workflow and every prerequisite.
    /// </summary>
    private void Toggle(object sender, RoutedEventArgs args)
    {
        if (Rows.SelectedItem is Schedule row && (row.Enabled ||
            new Confirmation(this, "Enable unattended live runs?", row.Summary + "\n" +
                editor.Plan.Describe(row.Action), "Enable").ShowDialog() == true))
        {
            Save(() => editor.Toggle(row));
        }
    }

    /// <summary>
    /// Remove only the selected definition.
    /// </summary>
    private void Remove(object sender, RoutedEventArgs args)
    {
        if (Rows.SelectedItem is Schedule row &&
            new Confirmation(this, "Remove schedule?", row.Summary, "Remove").ShowDialog() == true)
        {
            Save(() => editor.Replace(row, null));
        }
    }

    /// <summary>
    /// Save a validated workflow policy.
    /// </summary>
    private void Configure(object sender, RoutedEventArgs args)
    {
        Save(() => editor.Configure(TargetWorkflow.RunAction,
            Parents.SelectedItems.Cast<Workflow>().Select(w => w.RunAction).ToArray(), Retries.Text, Delay.Text));
    }
}
