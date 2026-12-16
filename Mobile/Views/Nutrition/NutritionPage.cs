using System.Collections.ObjectModel;
using MomentumGroves.Core.Dates;
using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.Service.Supabase;
using MomentumGroves.Mobile.ViewModels;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

internal sealed class NutritionPage : ContentPage
{
    private readonly SupabaseNutritionStore _store;
    private readonly NutritionDayViewModel _model;
    private readonly ObservableCollection<DiaryEntry> _entries = [];
    private readonly DatePicker _date = new() { TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center };
    private readonly Label _status = Text("", true);
    private readonly Label _queueStatus = Text("", true);
    private readonly Button _flags;
    private readonly VerticalStackLayout _overview = new() { Spacing = 8 };
    private readonly Grid _root = new();
    private readonly Grid _screen;
    private DayFlagsDialog? _flagsDialog;
    private IReadOnlyList<NutrientBand> _displayedBands = [];
    private (string Target, bool Sick, bool Cheat, bool Fibre, bool Incomplete)? _displayedOverview;
    private readonly VerticalStackLayout _entryActions = new() { Spacing = 8 };
    private readonly Label _empty = Text("No entries for this date.", true);
    private readonly Button _calculator;
    private CancellationTokenSource? _read;
    private bool _visible;
    private bool _mutating;
    private bool _opening;
    private bool _returningFromChild;
    private long _observedSyncRevision;

    /// <summary>
    /// Builds the dated diary, nutrition overview and entry actions.
    /// </summary>
    /// <param name="store">The authenticated nutrition store.</param>
    public NutritionPage(SupabaseNutritionStore store)
    {
        _store = store;
        _model = new(store);
        Title = "Nutrition";
        BackgroundColor = Color.FromArgb("#101417");
        _date.Date = DateTime.Today;
        _date.MinimumDate = DateTime.MinValue;
        _date.MaximumDate = DateTime.MaxValue.Date;
        _date.DateSelected += async (_, _) => await LoadAsync();
        var dates = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 6 };
        var previous = Action("", () => ChangeDateAsync(-1));
        var next = Action("", () => ChangeDateAsync(1));
        SemanticProperties.SetDescription(previous, "Previous day");
        SemanticProperties.SetDescription(next, "Next day");
        previous.MinimumWidthRequest = next.MinimumWidthRequest = 44;
        dates.Add(IconButton(previous, NutritionSymbol.Back), 0);
        dates.Add(_date, 1);
        dates.Add(IconButton(next, NutritionSymbol.Chevron), 2);
        _calculator = Action("Calculator", OpenCalculatorAsync);
        _flags = Action("Day flags", EditFlagsAsync);
        _flags.IsEnabled = _calculator.IsEnabled = false;
        _entryActions.Children.Add(NutritionLayout.Heading("Register intake"));
        _entryActions.Children.Add(NutritionLayout.Row(
            IconButton(Action("Foods", () => OpenLibraryAsync(NutritionLibraryKind.Foods)), NutritionSymbol.Food),
            IconButton(Action("Recipes", () => OpenLibraryAsync(NutritionLibraryKind.Recipes)), NutritionSymbol.Recipe),
            IconButton(Action("Servings", () => OpenLibraryAsync(NutritionLibraryKind.Servings)), NutritionSymbol.Serving)));
        _entryActions.Children.Add(NutritionLayout.Row(
            IconButton(Action("Add food", () => OpenEditorAsync(Date, null, false, null), true), NutritionSymbol.Plus),
            IconButton(Action("Add drink", () => OpenEditorAsync(Date, null, true, null), true), NutritionSymbol.Drink)));
        _entryActions.IsEnabled = false;

        var header = new VerticalStackLayout
        {
            Spacing = 8, Padding = new Thickness(0, 0, 0, 8),
            Children = { _overview, NutritionLayout.Row(IconButton(_calculator, NutritionSymbol.Calculator), IconButton(_flags, NutritionSymbol.Flag)), _entryActions, NutritionLayout.Heading("Diary entries"), _empty }
        };
        var list = new CollectionView { ItemsSource = _entries, Header = header, ItemTemplate = new DataTemplate(CreateEntryCard) };
        _screen = new Grid { Padding = 12, RowSpacing = 6, RowDefinitions = { new(GridLength.Auto), new(GridLength.Star) } };
        _screen.Add(new VerticalStackLayout
        {
            Spacing = 7,
            Children =
            {
                NutritionLayout.Surface(dates, padding: 5),
                NutritionLayout.Row(IconButton(Action("Refresh day", LoadAsync), NutritionSymbol.Refresh),
                    IconButton(Action("Pending changes", OpenPendingAsync), NutritionSymbol.Queue)),
                _queueStatus, _status
            }
        }, 0, 0);
        _screen.Add(list, 0, 1);
        _root.Add(_screen);
        Content = _root;
    }

    /// <summary>
    /// Dismisses the day flags dialog before navigating away.
    /// </summary>
    /// <returns>Whether back navigation was handled.</returns>
    protected override bool OnBackButtonPressed()
    {
        if (_flagsDialog is not { } dialog)
        {
            return base.OnBackButtonPressed();
        }

        _ = dialog.CancelAsync();
        return true;
    }

    private DateOnly Date => DateOnly.FromDateTime(_date.Date);

    /// <summary>
    /// Loads a newly opened date and reuses confirmed state after returning from child pages.
    /// </summary>
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _visible = true;
        _store.QueueChanged += OnQueueChanged;
        _ = RefreshPendingStatusAsync();
        if (Window is { } window)
        {
            window.Resumed += WindowResumed;
        }
        if (!_returningFromChild || _model.Day?.Date != CalendarDate.ToKey(Date) || _observedSyncRevision != _store.SyncRevision)
        {
            await LoadAsync();
        }
        _returningFromChild = false;
    }

    /// <summary>
    /// Cancels reads which can no longer update this screen.
    /// </summary>
    protected override void OnDisappearing()
    {
        if (Window is { } window)
        {
            window.Resumed -= WindowResumed;
        }
        _visible = false;
        if (_flagsDialog is { } dialog)
        {
            _ = dialog.CancelAsync();
        }
        _store.QueueChanged -= OnQueueChanged;
        _read?.Cancel();
        base.OnDisappearing();
    }

    /// <summary>
    /// Refreshes the visible date after the app returns to the foreground.
    /// </summary>
    /// <param name="sender">The application window.</param>
    /// <param name="args">The window event.</param>
    private async void WindowResumed(object? sender, EventArgs args)
    {
        await LoadAsync();
    }

    /// <summary>
    /// Changes the date by one day within the supported calendar.
    /// </summary>
    /// <param name="delta">The number of days to move.</param>
    /// <returns>A completed navigation task.</returns>
    private Task ChangeDateAsync(int delta)
    {
        if (!_mutating && (delta < 0 ? Date > DateOnly.MinValue : Date < DateOnly.MaxValue))
        {
            _date.Date = _date.Date.AddDays(delta);
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// Loads the selected day while coalescing redundant requests.
    /// </summary>
    /// <returns>A task that completes after loading or reporting an error.</returns>
    private async Task LoadAsync()
    {
        if (!_visible || _mutating)
        {
            return;
        }

        var date = Date;
        var key = CalendarDate.ToKey(date);
        if (_read is { IsCancellationRequested: false } && _loadingDate == date)
        {
            return;
        }
        var previous = _read;
        using var request = new CancellationTokenSource();
        _read = request;
        _loadingDate = date;
        var syncRevision = _store.SyncRevision;

        PrepareDayDisplay(key);
        _status.Text = "Loading nutrition…";

        try
        {
            if (previous is not null)
            {
                await previous.CancelAsync();
                request.Token.ThrowIfCancellationRequested();
            }

            var result = await _model.ReadAsync(date, request.Token);
            if (!request.IsCancellationRequested && _visible && Date == date)
            {
                _observedSyncRevision = syncRevision;
                _model.Apply(result.Day, result.Settings);
                ApplyDay(result.Day);
                _entryActions.IsEnabled = _calculator.IsEnabled = _flags.IsEnabled = true;
                _status.Text = result.Day.IsCached || result.Settings.IsCached ? "Showing cached data. Pending changes appear separately." : "";
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // The selected date or page changed.
        }
        catch (Exception exception)
        {
            ShowLoadFailure(exception, request.Token);
        }
        finally
        {
            if (_read == request)
            {
                _read = null;
            }
        }
    }

    /// <summary>
    /// Displays the load error and keeps offline entry actions available.
    /// </summary>
    /// <param name="exception">The failure reported by the day request.</param>
    /// <param name="token">The token for the selected day request.</param>
    private void ShowLoadFailure(Exception exception, CancellationToken token)
    {
        if (token.IsCancellationRequested || !_visible)
        {
            return;
        }

        _status.Text = Error(exception);
        if (_store.IsOffline)
        {
            _entryActions.IsEnabled = true;
        }
    }

    private DateOnly _loadingDate;

    /// <summary>
    /// Clears a different date or displays the cached diary while refreshing.
    /// </summary>
    /// <param name="key">The requested calendar date key.</param>
    private void PrepareDayDisplay(string key)
    {
        if (_model.Day?.Date != key)
        {
            _entries.Clear();
            _overview.Children.Clear();
            _displayedOverview = null;
            _empty.IsVisible = false;
            _entryActions.IsEnabled = _calculator.IsEnabled = _flags.IsEnabled = false;
        }
        else if (_model.Day is { } cached)
        {
            ApplyDay(cached);
            _entryActions.IsEnabled = _calculator.IsEnabled = _flags.IsEnabled = true;
        }
    }

    /// <summary>
    /// Applies a confirmed diary response and refreshes the overview.
    /// </summary>
    /// <param name="day">The refreshed diary.</param>
    private void ApplyDay(DiaryDay day)
    {
        if (day.Date != CalendarDate.ToKey(Date))
        {
            return;
        }
        if (!_entries.Select(entry => entry.Version).SequenceEqual(day.Entries.Select(entry => entry.Version)))
        {
            _entries.Clear();
            foreach (var entry in day.Entries)
            {
                _entries.Add(entry);
            }
        }
        if (_model.Settings is { } settings)
        {
            _model.Apply(day, settings);
        }
        UpdateOverview();
    }

    /// <summary>
    /// Displays confirmed totals, dated targets and read-only tracking flags.
    /// </summary>
    private void UpdateOverview()
    {
        if (_model.Day is not { } day)
        {
            return;
        }

        _empty.IsVisible = _entries.Count == 0;
        var settings = _model.Settings;
        var (bands, completeFiber) = _model.Overview();
        var effective = NutritionLayout.EffectiveTarget(settings, "Targets effective");
        var display = (effective, day.SickDay, day.CheatDay, day.FiberActive, day.Entries.Count > 0 && !completeFiber);
        if (_displayedOverview == display && _displayedBands.SequenceEqual(bands))
        {
            return;
        }

        _displayedOverview = display;
        _displayedBands = bands;
        _overview.Children.Clear();
        _overview.Children.Add(NutritionLayout.Heading("Daily nutrition"));
        _overview.Children.Add(Text(effective, true));
        if (day.SickDay || day.CheatDay)
        {
            var status = (day.SickDay, day.CheatDay) switch
            {
                (true, true) => "Sick Day + Cheat Day \u00b7 assessment paused",
                (true, false) => "Sick Day \u00b7 assessment paused",
                _ => "Cheat Day"
            };
            _overview.Children.Add(NutritionLayout.Surface(Text(status)));
        }

        if (bands.Count == 5)
        {
            _overview.Children.Add(NutritionLayout.Metric(bands[0], assessed: !day.SickDay));
            _overview.Children.Add(NutritionLayout.Row(
                NutritionLayout.Metric(bands[1], assessed: !day.SickDay),
                NutritionLayout.Metric(bands[2], assessed: !day.SickDay)));
            _overview.Children.Add(NutritionLayout.Row(
                NutritionLayout.Metric(bands[3], assessed: !day.SickDay),
                NutritionLayout.Metric(bands[4], assessed: !day.SickDay && day.FiberActive && completeFiber)));
        }
        if (!day.FiberActive || day.Entries.Count > 0 && !completeFiber)
        {
            _overview.Children.Add(Text(day.FiberActive ? "Fibre totals are incomplete for this date." : "Fibre tracking was inactive on this date.", true));
        }
    }

    /// <summary>
    /// Opens the calculator using the current date's confirmed target and settings version.
    /// </summary>
    /// <returns>The navigation task.</returns>
    private Task OpenCalculatorAsync()
    {
        return _model.Settings is { } settings ? OpenAsync(() => new CalculatorPage(_store, Date, settings, saved =>
        {
            _model.ApplySettings(saved);
            UpdateOverview();
        })) : Task.CompletedTask;
    }

    /// <summary>
    /// Opens one paginated library browser for the selected diary date.
    /// </summary>
    /// <param name="kind">The library to browse.</param>
    /// <returns>The navigation task.</returns>
    private Task OpenLibraryAsync(NutritionLibraryKind kind)
    {
        var date = Date;
        return OpenAsync(() => new NutritionLibraryPage(_store, kind,
            source => BuildEditor(date, null, false, source)));
    }

    /// <summary>
    /// Opens a manual or existing entry editor.
    /// </summary>
    /// <param name="date">The diary date.</param>
    /// <param name="entry">An existing entry, if editing.</param>
    /// <param name="drink">Whether a new manual entry is a drink.</param>
    /// <param name="source">An optional selected library source.</param>
    /// <returns>The navigation task.</returns>
    private Task OpenEditorAsync(DateOnly date, DiaryEntry? entry, bool drink, object? source)
    {
        return OpenAsync(() => BuildEditor(date, entry, drink, source));
    }

    /// <summary>
    /// Builds an editor that reports confirmed changes to this diary.
    /// </summary>
    /// <param name="date">The selected date.</param>
    /// <param name="entry">The original entry, if any.</param>
    /// <param name="drink">Whether a manual entry is a drink.</param>
    /// <param name="source">The optional library source.</param>
    /// <returns>The new editor page.</returns>
    private DiaryEditorPage BuildEditor(DateOnly date, DiaryEntry? entry, bool drink, object? source)
    {
        var original = entry?.Entry ?? DiaryPortions.Create(date, drink, source);
        return new(_store, date, original, entry?.Version, saved => ApplyEntry(date, saved), ApplyDay);
    }

    /// <summary>
    /// Adds or replaces only the confirmed diary row.
    /// </summary>
    /// <param name="date">The date of the confirmed entry.</param>
    /// <param name="saved">The server-confirmed entry.</param>
    private void ApplyEntry(DateOnly date, DiaryEntry saved)
    {
        if (Date != date || _model.Day is not { } day || _model.Settings is not { } settings)
        {
            return;
        }

        var current = _entries.FirstOrDefault(entry => entry.Entry["id"]?.ToString() == saved.Entry["id"]?.ToString());
        if (current is null)
        {
            _entries.Add(saved);
        }
        else
        {
            _entries[_entries.IndexOf(current)] = saved;
        }
        _model.Apply(day with { Entries = [.. _entries] }, settings);
        UpdateOverview();
    }

    /// <summary>
    /// Prevents repeated taps from pushing multiple nutrition pages.
    /// </summary>
    /// <param name="create">The destination factory.</param>
    /// <returns>The navigation task.</returns>
    private async Task OpenAsync(Func<Page> create)
    {
        if (_opening || _mutating || _read is not null || !_visible)
        {
            return;
        }
        _opening = true;
        _returningFromChild = true;
        try
        {
            await Navigation.PushAsync(create());
        }
        catch (Exception exception)
        {
            _returningFromChild = false;
            _status.Text = Error(exception);
        }
        finally
        {
            _opening = false;
        }
    }

    /// <summary>
    /// Creates a recycled card with edit, move and delete actions for one diary row.
    /// </summary>
    /// <returns>The entry card.</returns>
    private View CreateEntryCard()
    {
        var title = Text();
        var details = Text("", true);
        title.FontAttributes = FontAttributes.Bold;
        var card = new VerticalStackLayout { Spacing = 7, Children = { title, details } };
        card.Children.Add(NutritionLayout.Row(
            Action("Edit", () => card.BindingContext is DiaryEntry entry ? OpenEditorAsync(Date, entry, false, null) : Task.CompletedTask),
            Action("Move", () => card.BindingContext is DiaryEntry entry ? OpenMoveAsync(entry) : Task.CompletedTask),
            Action("Delete", () => card.BindingContext is DiaryEntry entry ? DeleteAsync(entry) : Task.CompletedTask)));
        card.BindingContextChanged += (_, _) =>
        {
            if (card.BindingContext is DiaryEntry entry)
            {
                title.Text = entry.Entry["name"]?.ToString();
                var quantity = EntryQuantity(entry);
                details.Text = $"{quantity} · {DiaryPortions.Number(entry.Entry["kcal"]):0.#} kcal\n{entry.Entry["notes"]}".TrimEnd();
            }
        };
        var surface = NutritionLayout.Surface(card);
        surface.Margin = new Thickness(0, 0, 0, 8);
        return surface;
    }

    /// <summary>
    /// Formats a diary quantity using the drink volume, measured amount or ingredient description.
    /// </summary>
    /// <param name="entry">The diary entry bound to the card.</param>
    /// <returns>The displayed quantity or null when no description is available.</returns>
    private static string? EntryQuantity(DiaryEntry entry)
    {
        if (entry.Entry["type"]?.ToString() == "drink")
        {
            return $"{entry.Entry["ml"] ?? entry.Entry["grams"]} ml";
        }

        return entry.Entry["unit"] is { } unit
            ? $"{entry.Entry["grams"]} {unit}" : entry.Entry["ingredients"]?.ToString();
    }

    /// <summary>
    /// Deletes the selected entry using its displayed version and refreshes if it conflicts.
    /// </summary>
    /// <param name="entry">The entry selected for deletion.</param>
    /// <returns>The deletion or conflict recovery task.</returns>
    private async Task DeleteAsync(DiaryEntry entry)
    {
        if (_mutating || _read is not null || !_visible)
        {
            return;
        }
        var date = Date;
        _mutating = true;
        _date.IsEnabled = false;
        var refresh = false;
        string? failure = null;
        try
        {
            if (!await DisplayAlert("Delete entry?", entry.Entry["name"]?.ToString() ?? "", "Delete", "Cancel"))
            {
                return;
            }

            await _model.DeleteAsync(date, entry);
            _entries.Remove(entry);
            if (_model.Day is { } day && _model.Settings is { } settings)
            {
                _model.Apply(day with { Entries = [.. _entries] }, settings);
            }
            UpdateOverview();
            _status.Text = "Entry deleted.";
        }
        catch (NutritionQueuedException exception)
        {
            _status.Text = exception.Message;
        }
        catch (Exception exception)
        {
            refresh = true;
            failure = Error(exception);
        }
        finally
        {
            _mutating = false;
            _date.IsEnabled = true;
        }
        if (refresh && _visible)
        {
            await LoadAsync();
            _status.Text = _entries.Any(item => item.Entry["id"]?.ToString() == entry.Entry["id"]?.ToString())
                ? $"{failure} Review the diary before deleting again." : "The entry is absent from the refreshed diary.";
        }
    }

    /// <summary>
    /// Opens the queue without changing the displayed diary date.
    /// </summary>
    /// <returns>The navigation task.</returns>
    private Task OpenPendingAsync()
    {
        return OpenAsync(() =>
        {
            _returningFromChild = false;
            return new PendingNutritionPage(_store);
        });
    }

    /// <summary>
    /// Refreshes the queue badge and confirmed diary after background replay.
    /// </summary>
    /// <param name="sender">The nutrition queue service.</param>
    /// <param name="args">The queue change notification.</param>
    private void OnQueueChanged(object? sender, EventArgs args)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            await RefreshPendingStatusAsync();
            if (_visible && !_store.IsOffline)
            {
                await LoadAsync();
            }
        });
    }

    /// <summary>
    /// Displays durable pending changes separately from the confirmed diary.
    /// </summary>
    /// <returns>The badge refresh task.</returns>
    private async Task RefreshPendingStatusAsync()
    {
        try
        {
            var pending = await _store.PendingAsync();
            if (_visible)
            {
                _queueStatus.Text = pending.Count == 0 ? "" : $"{pending.Count} pending or unresolved change(s)";
                _queueStatus.IsVisible = pending.Count > 0;
            }
        }
        catch (Exception exception)
        {
            if (_visible)
            {
                _queueStatus.Text = Error(exception);
                _queueStatus.IsVisible = true;
            }
        }
    }

    /// <summary>
    /// Opens an atomic move editor for an existing diary entry.
    /// </summary>
    /// <param name="entry">The original entry and captured version.</param>
    /// <returns>The navigation task.</returns>
    private Task OpenMoveAsync(DiaryEntry entry)
    {
        var date = Date;
        return OpenAsync(() => new MoveDiaryEntryPage(entry.Entry["name"]?.ToString() ?? "Entry", date,
            destination => MoveEntryAsync(date, destination, entry)));
    }

    /// <summary>
    /// Removes the source row only when the server confirms the atomic date change.
    /// </summary>
    /// <param name="date">The original date.</param>
    /// <param name="destination">The new date.</param>
    /// <param name="entry">The original entry and version.</param>
    /// <returns>The mutation task.</returns>
    private async Task MoveEntryAsync(DateOnly date, DateOnly destination, DiaryEntry entry)
    {
        try
        {
            await _store.MoveEntryAsync(date, destination, entry);
            if (Date == date && _model.Day is { } day && _model.Settings is { } settings)
            {
                _entries.Remove(entry);
                _model.Apply(day with { Entries = [.. _entries] }, settings);
                UpdateOverview();
                _status.Text = $"Entry moved to {destination:d}.";
            }
        }
        catch (NutritionQueuedException exception)
        {
            _status.Text = exception.Message;
            throw;
        }
        catch (NutritionConflictException)
        {
            _returningFromChild = false;
            throw;
        }
    }

    /// <summary>
    /// Changes the selected Sick Day or Cheat Day flag using the originally displayed values.
    /// </summary>
    /// <returns>The confirmation and update task.</returns>
    private async Task EditFlagsAsync()
    {
        if (_mutating || _read is not null || _model.Day is not { } day || day.Date != CalendarDate.ToKey(Date))
        {
            return;
        }

        var date = Date;
        _mutating = true;
        _date.IsEnabled = false;
        var conflict = false;
        try
        {
            var dialog = new DayFlagsDialog(day.SickDay, day.CheatDay);
            _flagsDialog = dialog;
            _screen.IsEnabled = false;
            AutomationProperties.SetExcludedWithChildren(_screen, true);
            NavigationPage.SetHasBackButton(this, false);
            _root.Add(dialog);
            var choice = await dialog.Choice;
            _root.Children.Remove(dialog);
            _flagsDialog = null;
            _screen.IsEnabled = true;
            AutomationProperties.SetExcludedWithChildren(_screen, false);
            NavigationPage.SetHasBackButton(this, true);
            if (choice is not { } flags || flags == (day.SickDay, day.CheatDay))
            {
                return;
            }

            var confirmed = await _store.SaveFlagsAsync(date, day, flags.Sick, flags.Cheat);
            ApplyDay(day with { SickDay = confirmed.SickDay, CheatDay = confirmed.CheatDay });
            _status.Text = "Day flags saved.";
        }
        catch (NutritionQueuedException exception)
        {
            _status.Text = exception.Message;
        }
        catch (Exception exception)
        {
            conflict = exception is NutritionConflictException;
            _status.Text = Error(exception);
        }
        finally
        {
            _mutating = false;
            _date.IsEnabled = true;
        }
        if (conflict)
        {
            await LoadAsync();
            _status.Text = "The day flags changed elsewhere. Review the refreshed values before editing again.";
        }
    }
}
