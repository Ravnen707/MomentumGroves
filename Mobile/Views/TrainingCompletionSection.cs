using MomentumGroves.Core.Training;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Data.Supabase;

namespace MomentumGroves.Mobile.Views;

internal sealed class TrainingCompletionSection : VerticalStackLayout
{
    private readonly SupabaseTrainingStore? _store;
    private readonly Label _status = Nutrition.NutritionControls.Text("", true);

    private readonly Label _unavailable =
        Nutrition.NutritionControls.Text("Weekly completion is available only for dashboard programmes.", true);

    private readonly CheckBox _check = new() { IsEnabled = false };
    private readonly Dictionary<string, bool> _confirmed = new(StringComparer.Ordinal);
    private string? _selected;
    private bool _binding, _loaded;
    public event EventHandler? CompletionChanged;

    private CancellationTokenSource? _read;
    private Task? _readTask;
    private DateOnly _weekStart;
    private DateOnly _requestedDate;
    public DateOnly? SelectedDate { get; set; }
    public DateOnly Day => SelectedDate ?? DateOnly.FromDateTime(DateTime.Today);
    private bool _visible, _saving, _refreshAfterSave;
    private bool _changeNeedsRetry;

    /// <summary>
    /// Creates the selected programme's checkbox and explains unavailable completion in standalone mode.
    /// </summary>
    /// <param name="store">The authenticated Supabase store, or null in standalone mode.</param>
    public TrainingCompletionSection(SupabaseTrainingStore? store)
    {
        _store = store;
        IsVisible = false;
        Spacing = 6;
        var label = Nutrition.NutritionControls.Text("Completed in selected week");
        label.VerticalOptions = LayoutOptions.Center;
        SemanticProperties.SetDescription(_check, label.Text);
        _check.CheckedChanged += OnCheckedChanged;
        Children.Add(new HorizontalStackLayout { Spacing = 6, Children = { _check, label } });
        if (store == null)
        {
            _unavailable.Text = "Weekly completion requires Supabase.";
        }

        _unavailable.IsVisible = store == null;
        Children.Add(_unavailable);
        SetStatus("");
        Children.Add(_status);
    }

    /// <summary>
    /// Shows the section and refreshes the current local week.
    /// </summary>
    /// <returns>The completion refresh task.</returns>
    public Task ShowAsync()
    {
        _visible = true;
        return RefreshAsync();
    }

    /// <summary>
    /// Clears the displayed account data and cancels any obsolete read.
    /// </summary>
    public void Hide()
    {
        _visible = false;
        _changeNeedsRetry = false;
        _check.IsEnabled = false;
        _read?.Cancel();
        ClearWeek();
        SetStatus("");
    }

    /// <summary>
    /// Refreshes completion when the selected date changes or the live date rolls over.
    /// </summary>
    /// <returns>The refresh task if the displayed date changed.</returns>
    public Task RefreshIfWeekChangedAsync()
    {
        return Day != _requestedDate ? RefreshAsync() : Task.CompletedTask;
    }

    /// <summary>
    /// Loads the current dashboard programmes without reloading the training list.
    /// </summary>
    /// <param name="notice">An optional save outcome to display after reconciliation.</param>
    /// <returns>The active weekly read task, or a completed task when the refresh is deferred or hidden.</returns>
    public Task RefreshAsync(string? notice = null)
    {
        if (!_visible || _store == null)
        {
            return Task.CompletedTask;
        }

        var selectedDate = Day;
        var start = TrainingWeek.Start(selectedDate);
        if (selectedDate != _requestedDate)
        {
            _requestedDate = selectedDate;
            _check.IsEnabled = false;
            _read?.Cancel();
            _weekStart = start;
            ClearWeek();
            SetStatus("");
        }

        if (_saving)
        {
            _refreshAfterSave = true;
            return Task.CompletedTask;
        }

        if (_read is { IsCancellationRequested: false } && _readTask is not null)
        {
            return _readTask;
        }

        _readTask = ReadWeekAsync(_store, selectedDate, notice);
        return _readTask;
    }

    /// <summary>
    /// Loads and displays the requested week while the read owns the checkbox state.
    /// </summary>
    /// <param name="store">The active cloud training store.</param>
    /// <param name="selectedDate">The local date sent to the completion RPC.</param>
    /// <param name="notice">An optional save outcome to display after reconciliation.</param>
    /// <returns>The task that finishes after the read and its UI update.</returns>
    private async Task ReadWeekAsync(SupabaseTrainingStore store, DateOnly selectedDate, string? notice)
    {
        using var request = new CancellationTokenSource();
        _read = request;
        _check.IsEnabled = false;
        SetStatus(notice ?? "Loading weekly completion…");
        try
        {
            var result = await store.ReadCompletionAsync(selectedDate, request.Token);
            if (request.IsCancellationRequested)
            {
                return;
            }

            _confirmed.Clear();
            foreach (var programme in result.Programmes!)
            {
                _confirmed[programme.ProgrammeId] = programme.Completed == true;
            }

            _loaded = true;
            SetStatus(notice ?? "");
            CompletionChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // A cancelled read must not replace the current completion state.
        }
        catch (Exception exception)
        {
            if (!request.IsCancellationRequested)
            {
                _loaded = false;
                SetStatus(exception is DataStoreException
                    ? exception.Message
                    : "Couldn't load weekly completion. Open the programme list to retry.");
            }
        }
        finally
        {
            if (_read == request)
            {
                _read = null;
                _readTask = null;
                BindSelection();
            }
        }
    }

    /// <summary>Removes the previous account or week's completion snapshot.</summary>
    private void ClearWeek()
    {
        _loaded = false;
        _confirmed.Clear();
        BindSelection();
        CompletionChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Reads the confirmed checkmark without changing completion.</summary>
    /// <param name="id">The stable programme ID.</param>
    /// <returns>Whether the selected week contains a completion.</returns>
    public bool IsCompleted(string id)
    {
        return !string.IsNullOrWhiteSpace(id) && _confirmed.GetValueOrDefault(id);
    }

    /// <summary>Displays the chosen programme without issuing a completion write.</summary>
    /// <param name="id">The selected programme ID or null for an empty list.</param>
    public void SelectProgramme(string? id)
    {
        _selected = id;
        BindSelection();
    }

    /// <summary>Reflects confirmed state and restricts writes to eligible dashboard programmes.</summary>
    private void BindSelection()
    {
        _binding = true;
        try
        {
            IsVisible = _selected != null;
            _check.IsChecked = _selected != null && IsCompleted(_selected);
            var eligible = _selected != null && _confirmed.ContainsKey(_selected);
            _unavailable.IsVisible = _store == null || (_loaded && !eligible && _read == null && !_saving);
            _check.IsEnabled = _visible && _loaded && !_saving && _read == null && eligible;
        }
        finally
        {
            _binding = false;
        }
    }

    /// <summary>Submits only a user change against the displayed programme and week.</summary>
    /// <param name="sender">The completion checkbox.</param>
    /// <param name="args">The requested completion state.</param>
    private async void OnCheckedChanged(object? sender, CheckedChangedEventArgs args)
    {
        if (_binding || !_visible || _selected is not { } programmeId || args.Value == IsCompleted(programmeId))
        {
            return;
        }

        var weekStart = _weekStart;
        var enabled = _check.IsEnabled;
        BindSelection();
        if (!enabled)
        {
            _changeNeedsRetry = true;
            SetStatus("");
            return;
        }

        await SaveAsync(programmeId, weekStart, args.Value);
    }

    /// <summary>Saves the captured programme and reconciles ambiguous responses with the server.</summary>
    /// <param name="programmeId">The stable dashboard ID.</param>
    /// <param name="weekStart">The displayed Monday.</param>
    /// <param name="completed">The user's requested state.</param>
    /// <returns>The save and any reconciliation read.</returns>
    private async Task SaveAsync(string programmeId, DateOnly weekStart, bool completed)
    {
        if (_store == null)
        {
            return;
        }

        _changeNeedsRetry = false;
        var selectedDate = Day;
        if (TrainingWeek.Start(selectedDate) != weekStart)
        {
            await RefreshAsync("The week changed. Try the change again for the selected week.");
            return;
        }

        _saving = true;
        _check.IsEnabled = false;
        SetStatus("Saving completion…");
        string? notice = null;
        try
        {
            var result = await _store.SaveCompletionAsync(programmeId, selectedDate, completed);
            if (result.Status == "missing")
            {
                notice = "This programme is no longer in the dashboard group.";
            }
            else if (_visible && _weekStart == weekStart && !_refreshAfterSave)
            {
                _confirmed[programmeId] = result.Completed == true;
                CompletionChanged?.Invoke(this, EventArgs.Empty);
                SetStatus("");
            }
        }
        catch (Exception)
        {
            notice = "Couldn't confirm the change. Showing the saved state.";
        }
        finally
        {
            _saving = false;
        }

        var refresh = _refreshAfterSave || notice is not null;
        _refreshAfterSave = false;
        if (refresh)
        {
            await RefreshAsync(notice);
        }
        else
        {
            BindSelection();
        }
    }

    /// <summary>
    /// Shows operation feedback and keeps a rejected change visible until the next accepted attempt.
    /// </summary>
    /// <param name="message">The completion status text.</param>
    private void SetStatus(string message)
    {
        if (_changeNeedsRetry)
        {
            const string retry = "Your change wasn't applied. Try again when the checkbox is available.";
            message = message.Length == 0 ? retry : $"{message} {retry}";
        }

        _status.Text = message;
        _status.IsVisible = message.Length > 0;
    }
}
