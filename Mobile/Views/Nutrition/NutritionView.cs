using MomentumGroves.Core.Dates;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.Service.Supabase;
using MomentumGroves.Mobile.ViewModels;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

internal sealed class NutritionView : ContentView
{
    private readonly SupabaseNutritionStore _store;
    private readonly NutritionDayViewModel _model;
    private readonly DatePicker _date = new() { Format = "dd.MM.yyyy", HorizontalOptions = LayoutOptions.Center };
    private readonly Label _status = Text("", true);
    private readonly Label _queueStatus = Text("", true);
    private readonly Button _sick;
    private readonly Button _cheat;
    private readonly Border _dates;
    private readonly Grid _flags;
    private readonly VerticalStackLayout _overview = new() { Spacing = 10 };
    private readonly ContentPage _host;
    private readonly bool _diary;
    private ContentPage? _logPage;
    public bool Busy => _opening || _mutating;
    private IReadOnlyList<NutrientBand> _displayedBands = [];
    private (string Date, string Target, bool Sick, bool Cheat, bool Fibre, bool Incomplete)? _displayedOverview;
    private readonly Label _empty = Text("No entries for this date.", true);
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
    /// <param name="host">The page owning alerts and navigation.</param>
    /// <param name="model">The shared date and confirmed diary snapshot.</param>
    /// <param name="diary">Whether to display consumption history.</param>
    /// <param name="achievements">Optional achievement shortcut for the overview header.</param>
    public NutritionView(SupabaseNutritionStore store, ContentPage host, NutritionDayViewModel model,
        bool diary = false, View? achievements = null)
    {
        _host = host;
        _store = store;
        _model = model;
        _diary = diary;
        SemanticProperties.SetDescription(_date, "Selected diary date");
        _date.MinimumDate = DateTime.MinValue;
        _date.MaximumDate = DateTime.MaxValue.Date;
        _date.Date = Date.ToDateTime(TimeOnly.MinValue);
        _date.DateSelected += async (_, _) =>
        {
            if (_visible && _date.Date is DateTime selected)
            {
                _model.SelectedDate = DateOnly.FromDateTime(selected);
                await LoadAsync();
            }
        };
        var dates = new Grid
        {
            ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 6
        };
        var previous = Action("", () => ChangeDateAsync(-1));
        var next = Action("", () => ChangeDateAsync(1));
        SemanticProperties.SetDescription(previous, "Previous day");
        SemanticProperties.SetDescription(next, "Next day");
        previous.MinimumWidthRequest = next.MinimumWidthRequest = 44;
        dates.Add(IconButton(previous, NutritionSymbol.Back), 0);
        dates.Add(_date, 1);
        dates.Add(IconButton(next, NutritionSymbol.Chevron), 2);
        _dates = NutritionLayout.Surface(dates, padding: 4);
        _sick = Action("Sick day", () => EditFlagsAsync(true));
        _cheat = Action("Cheat day", () => EditFlagsAsync(false));
        _flags = NutritionLayout.Row(_sick, _cheat);
        _flags.IsVisible = !diary;
        _flags.IsEnabled = false;
        _queueStatus.IsVisible = false;
        _status.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(Label.Text))
            {
                _status.IsVisible = !string.IsNullOrEmpty(_status.Text);
            }
        };
        var header = new VerticalStackLayout
        {
            Spacing = 10, Padding = new Thickness(0, 0, 0, 10),
            Children =
            {
                _dates, _flags, _status, _overview,
                IconButton(Action("Refresh day", LoadAsync), NutritionSymbol.Refresh),
                _queueStatus, _empty
            }
        };
        _empty.IsVisible = false;
        var list = new CollectionView { Header = header, SelectionMode = SelectionMode.None };
        if (diary)
        {
            list.ItemTemplate = new DataTemplate(CreateEntryCard);
            list.ItemsSource = _model.Entries;
        }
        else
        {
            list.ItemsSource = Array.Empty<DiaryEntry>();
            header.Children.Insert(0,
                NutritionLayout.Banner(
                "Nutrition", "Monitoring and nutritional overview", NutritionSymbol.Calories, achievements));
            header.Children.Add(IconButton(Action("Pending changes", OpenPendingAsync), NutritionSymbol.Queue));
        }

        Content = new Grid { Padding = NutritionLayout.SectionPadding, Children = { list } };
    }

    private DateOnly Date => _model.SelectedDate;

    /// <summary>
    /// Loads a newly opened date and reuses confirmed state after returning from child pages.
    /// </summary>
    /// <returns>The initial read for the visible date, when required.</returns>
    public async Task ActivateAsync()
    {
        if (_visible)
        {
            return;
        }

        var dateChanged = _date.Date != Date.ToDateTime(TimeOnly.MinValue);
        _date.Date = Date.ToDateTime(TimeOnly.MinValue);
        _visible = true;
        _store.QueueChanged += OnQueueChanged;
        _ = RefreshPendingStatusAsync();
        if (Window is { } window)
        {
            window.Resumed += WindowResumed;
        }

        var returning = _returningFromChild;
        _returningFromChild = false;
        if (!returning || dateChanged || _model.Day?.Date != CalendarDate.ToKey(Date) ||
            _observedSyncRevision != _store.SyncRevision)
        {
            await LoadAsync();
        }
    }

    /// <summary>
    /// Cancels reads which can no longer update this screen.
    /// </summary>
    public void Deactivate()
    {
        if (Window is { } window)
        {
            window.Resumed -= WindowResumed;
        }

        _visible = false;
        _store.QueueChanged -= OnQueueChanged;
        _read?.Cancel();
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
            _date.Date = Date.AddDays(delta).ToDateTime(TimeOnly.MinValue);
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
        _flags.IsEnabled = false;
        SetStatus(_status, "Loading nutrition…");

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
                _flags.IsEnabled = true;
                SetStatus(_status,
                    result.Day.IsCached || result.Settings.IsCached
                        ? "Showing cached data. Pending changes appear separately."
                        : "");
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
    /// Displays the load error and keeps confirmed flag controls available.
    /// </summary>
    /// <param name="exception">The failure reported by the day request.</param>
    /// <param name="token">The token for the selected day request.</param>
    private void ShowLoadFailure(Exception exception, CancellationToken token)
    {
        if (token.IsCancellationRequested || !_visible)
        {
            return;
        }

        SetStatus(_status, Error(exception), "ErrorColor");
        _flags.IsEnabled = _model.Day?.Date == CalendarDate.ToKey(Date);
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
            SetAppearance(false, false);
            _model.Entries.Clear();
            _overview.Children.Clear();
            _displayedOverview = null;
            _empty.IsVisible = false;
            _flags.IsEnabled = false;
        }
        else if (_model.Day is { } cached)
        {
            ApplyDay(cached);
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

        if (!_model.Entries.Select(entry => (entry.Entry["id"]?.ToString(), entry.Version))
                .SequenceEqual(day.Entries.Select(entry => (entry.Entry["id"]?.ToString(), entry.Version))))
        {
            _model.Entries.Clear();
            foreach (var entry in day.Entries)
            {
                _model.Entries.Add(entry);
            }
        }

        if (_model.Day?.Date == day.Date && _model.Settings is { } settings)
        {
            _model.Apply(day, settings);
        }
        else
        {
            SetAppearance(day.SickDay, day.CheatDay);
        }

        UpdateOverview();
    }

    /// <summary>
    /// Displays confirmed totals, dated targets and tracking flags.
    /// </summary>
    private void UpdateOverview()
    {
        if (_model.Day is not { } day || day.Date != CalendarDate.ToKey(Date))
        {
            return;
        }

        _empty.IsVisible = _diary && _model.Entries.Count == 0;
        SetAppearance(day.SickDay, day.CheatDay);
        var (bands, completeFiber) = _diary ? (Array.Empty<NutrientBand>(), false) : _model.Overview();
        var off = NutritionCalendar.Excluded(day.Date, day.BreakDates);
        var effective = off ? "Logged amounts only" : NutritionLayout.EffectiveTarget(_model.Settings, "Targets effective");
        var display = (day.Date, effective, day.SickDay, day.CheatDay, day.FiberActive, day.Entries.Count > 0 && !completeFiber);
        if (_displayedOverview == display && _displayedBands.SequenceEqual(bands))
        {
            return;
        }

        _displayedOverview = display;
        _displayedBands = bands;
        _overview.Children.Clear();
        var greeting = NutritionCalendar.Greeting(day.Date);
        if (greeting.Length > 0)
        {
            var title = NutritionLayout.Heading(greeting);
            title.HorizontalTextAlignment = TextAlignment.Center;
            title.SetDynamicResource(Label.TextColorProperty,
                day.Date.EndsWith("-12-24", StringComparison.Ordinal) ? NutritionLayout.Normal : NutritionLayout.Warning);
            _overview.Children.Add(NutritionLayout.Surface(title, highlight: true));
        }
        if (off)
        {
            _overview.Children.Add(Text("Nutrition day off · Log if you like. No assessment or weekly impact."));
        }
        else if (day.SickDay || day.CheatDay)
        {
            var status = day.SickDay
                ? "Sick day active · assessment paused"
                : "Cheat day active · intake counts towards balance";
            if (day.SickDay && day.CheatDay)
            {
                status = "Sick and cheat day active · assessment paused";
            }

            var message = Text(status);
            message.SetDynamicResource(Label.TextColorProperty, NutritionLayout.Accent);
            var notice = NutritionLayout.Surface(message, highlight: true);
            _overview.Children.Add(notice);
        }

        if (_diary)
        {
            return;
        }

        _overview.Children.Add(NutritionLayout.Heading("Daily nutrition"));
        _overview.Children.Add(Text(effective, true));
        if (bands.Count == 5)
        {
            _overview.Children.Add(NutritionLayout.DailySummary(bands, day.FiberActive && completeFiber));
        }
        /*if (!day.FiberActive || day.Entries.Count > 0 && !completeFiber)
        {
            _overview.Children.Add(Text(day.FiberActive ? "Fibre totals are incomplete for this date." : "Fibre tracking was inactive on this date.", true));
        }*/
    }

    /// <summary>Publishes the selected day across the app and updates both independent flag controls.</summary>
    /// <param name="sick">The confirmed sick flag.</param>
    /// <param name="cheat">The confirmed cheat flag.</param>
    private void SetAppearance(bool sick, bool cheat)
    {
        ((App)Application.Current!).SelectDay(Date, sick, cheat);
        StyleToggle(_sick, sick, NutritionLayout.Sick);
        StyleToggle(_cheat, cheat, NutritionLayout.Cheat);
    }

    /// <summary>Reflects a confirmed flag visually and for screen readers.</summary>
    /// <param name="button">The toggle button.</param>
    /// <param name="active">Whether the flag is set.</param>
    /// <param name="accent">The flag's active colour.</param>
    private static void StyleToggle(Button button, bool active, string accent)
    {
        NutritionLayout.Flag(button, active, accent);
        button.FontAttributes = active ? FontAttributes.Bold : FontAttributes.None;
        SemanticProperties.SetDescription(button, $"{button.Text}, {(active ? "on" : "off")}");
    }

    /// <summary>Reads the dated settings before opening Training's calculator.</summary>
    /// <returns>The calculator for the captured date.</returns>
    public async Task<Page> CreateCalculatorAsync()
    {
        var date = Date;
        var settings = await _store.ReadSettingsAsync(date, CancellationToken.None);
        return new CalculatorPage(_store, date, settings, saved =>
        {
            if (_model.Day?.Date == CalendarDate.ToKey(date))
            {
                _model.ApplySettings(saved);
            }
        });
    }

    /// <summary>Reuses one log per account so only one collection view observes the shared diary.</summary>
    /// <returns>The log with its own navigation and visibility lifecycle.</returns>
    public Page CreateLog()
    {
        if (_logPage != null)
        {
            return _logPage;
        }

        var page = new ConsumptionLogPage { Title = "Log" };
        page.Content = new NutritionView(_store, page, _model, diary: true);
        _logPage = page;
        return page;
    }

    /// <summary>Captures the selected date for the lifetime of a searchable registration.</summary>
    /// <param name="library">Creates an account-bound cursor for each source.</param>
    /// <param name="source">Optional initial selection from a library shortcut.</param>
    /// <returns>The registration page.</returns>
    public Page CreateRegistration(Func<NutritionLibraryKind, NutritionLibraryViewModel> library, object? source = null)
    {
        var date = Date;
        return new DiaryEditorPage(_store, date, DiaryPortions.Create(date, false, source), null,
            saved => ApplyEntry(date, saved), ApplyDay, library, source);
    }

    /// <summary>
    /// Opens the selected entry for editing.
    /// </summary>
    /// <param name="entry">The selected consumption record.</param>
    /// <returns>The navigation task.</returns>
    private Task OpenEditorAsync(DiaryEntry entry)
    {
        return OpenAsync(() => BuildEditor(Date, entry));
    }

    /// <summary>
    /// Builds an editor that reports confirmed changes to this diary.
    /// </summary>
    /// <param name="date">The selected date.</param>
    /// <param name="entry">The original entry, if any.</param>
    /// <returns>The historical entry editor.</returns>
    private DiaryEditorPage BuildEditor(DateOnly date, DiaryEntry entry)
    {
        return new DiaryEditorPage(_store, date, entry.Entry, entry.Version, saved => ApplyEntry(date, saved),
            ApplyDay);
    }

    /// <summary>
    /// Adds or replaces only the confirmed diary row.
    /// </summary>
    /// <param name="date">The date of the confirmed entry.</param>
    /// <param name="saved">The server-confirmed entry.</param>
    private void ApplyEntry(DateOnly date, DiaryEntry saved)
    {
        if (Date != date || _model.Day is not { } day || day.Date != CalendarDate.ToKey(date) ||
            _model.Settings is not { } settings)
        {
            return;
        }

        var current =
            _model.Entries.FirstOrDefault(entry => entry.Entry["id"]?.ToString() == saved.Entry["id"]?.ToString());
        if (current is null)
        {
            _model.Entries.Add(saved);
        }
        else
        {
            _model.Entries[_model.Entries.IndexOf(current)] = saved;
        }

        _model.Apply(day with { Entries = [.. _model.Entries] }, settings);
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
            await HomePage.PushSectionAsync(_host, create());
        }
        catch (Exception exception)
        {
            _returningFromChild = false;
            SetStatus(_status, Error(exception), "ErrorColor");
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
            Action("Edit", () => card.BindingContext is DiaryEntry entry ? OpenEditorAsync(entry) : Task.CompletedTask),
            Action("Move", () => card.BindingContext is DiaryEntry entry ? OpenMoveAsync(entry) : Task.CompletedTask),
            Action("Delete", () => card.BindingContext is DiaryEntry entry ? DeleteAsync(entry) : Task.CompletedTask,
                destructive: true)));
        var copy = Action("Copy meal", () => card.BindingContext is DiaryEntry entry ? OpenCopyAsync(entry) : Task.CompletedTask);
        card.Children.Add(copy);
        card.BindingContextChanged += (_, _) =>
        {
            if (card.BindingContext is DiaryEntry entry)
            {
                copy.IsVisible = entry.Entry["type"]?.ToString() != "drink";
                title.Text = entry.Entry["name"]?.ToString();
                var quantity = EntryQuantity(entry);
                var calories = NutritionPrecision.Field(DiaryPortions.Number(entry.Entry["kcal"]));
                details.Text =
                    $"{quantity} · {calories?.ToString("0.##") ?? "Unknown"} kcal\n{entry.Entry["notes"]}"
                        .TrimEnd();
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
            ? $"{entry.Entry["grams"]} {unit}"
            : entry.Entry["ingredients"]?.ToString();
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
            if (!await _host.DisplayAlert("Delete entry?", entry.Entry["name"]?.ToString() ?? "", "Delete", "Cancel"))
            {
                return;
            }

            if (!_visible || Date != date)
            {
                return;
            }

            NavigationPage.SetHasBackButton(_host, false);
            await _model.DeleteAsync(date, entry);
            ApplyDeletedEntry(date, entry);
        }
        catch (NutritionQueuedException exception)
        {
            SetStatus(_status, exception.Message, "ErrorColor");
        }
        catch (Exception exception)
        {
            refresh = true;
            failure = Error(exception);
        }
        finally
        {
            NavigationPage.SetHasBackButton(_host, true);
            _mutating = false;
            _date.IsEnabled = true;
        }

        if (refresh && _visible)
        {
            await LoadAsync();
            SetStatus(_status, _model.Entries.Any(item => item.Entry["id"]?.ToString() == entry.Entry["id"]?.ToString())
                ? $"{failure} Review the diary before deleting again."
                : "The entry is absent from the refreshed diary.", NutritionLayout.Warning);
        }
    }

    /// <summary>Updates the overview only if it still displays the deleted entry's day.</summary>
    /// <param name="date">The date captured before confirmation.</param>
    /// <param name="entry">The deleted diary entry.</param>
    private void ApplyDeletedEntry(DateOnly date, DiaryEntry entry)
    {
        if (Date != date || _model.Day is not { } day || day.Date != CalendarDate.ToKey(date) ||
            _model.Settings is not { } settings)
        {
            return;
        }

        _model.Entries.Remove(entry);
        _model.Apply(day with { Entries = [.. _model.Entries] }, settings);
        UpdateOverview();
        SetStatus(_status, "Entry deleted.");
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
                SetStatus(_queueStatus, pending.Count == 0 ? "" : $"{pending.Count} pending or unresolved change(s)");
                _queueStatus.IsVisible = pending.Count > 0;
            }
        }
        catch (Exception exception)
        {
            if (_visible)
            {
                SetStatus(_queueStatus, Error(exception), "ErrorColor");
                _queueStatus.IsVisible = true;
            }
        }
    }

    /// <summary>
    /// Opens a destination picker with a stable registration identity across retries.
    /// </summary>
    /// <param name="entry">Displayed meal snapshot.</param>
    /// <returns>The navigation task.</returns>
    private Task OpenCopyAsync(DiaryEntry entry)
    {
        var date = Date;
        var copy = DiaryPortions.Copy(entry.Entry, date);
        return OpenAsync(() => new MoveDiaryEntryPage(entry.Entry["name"]?.ToString() ?? "Meal", date,
            async destination =>
            {
                copy["date"] = CalendarDate.ToKey(destination);
                try
                {
                    var saved = await _store.SaveEntryAsync(destination, copy, null);
                    if (destination == date)
                    {
                        ApplyEntry(date, saved);
                    }

                    SetStatus(_status, $"Meal copied to {destination:d}.");
                }
                catch (NutritionQueuedException exception)
                {
                    SetStatus(_status, exception.Message, "ErrorColor");
                    throw;
                }
            }, true));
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
            if (Date == date && _model.Day is { } day && day.Date == CalendarDate.ToKey(date) &&
                _model.Settings is { } settings)
            {
                _model.Entries.Remove(entry);
                _model.Apply(day with { Entries = [.. _model.Entries] }, settings);
                UpdateOverview();
                SetStatus(_status, $"Entry moved to {destination:d}.");
            }
        }
        catch (NutritionQueuedException exception)
        {
            SetStatus(_status, exception.Message, "ErrorColor");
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
    /// <param name="toggleSick">Whether to toggle sick instead of cheat.</param>
    /// <returns>The confirmation and update task.</returns>
    private async Task EditFlagsAsync(bool toggleSick)
    {
        if (!_visible || _mutating || _read is not null || _model.Day is not { } day ||
            day.Date != CalendarDate.ToKey(Date))
        {
            return;
        }

        var date = Date;
        _mutating = true;
        _flags.IsEnabled = _date.IsEnabled = false;
        var conflict = false;
        try
        {
            var confirmed = await _store.SaveFlagsAsync(date, day, toggleSick ? !day.SickDay : day.SickDay,
                toggleSick ? day.CheatDay : !day.CheatDay);
            ApplyDay(day with { SickDay = confirmed.SickDay, CheatDay = confirmed.CheatDay });
            SetStatus(_status, "");
        }
        catch (NutritionQueuedException exception)
        {
            SetStatus(_status, exception.Message, "ErrorColor");
        }
        catch (Exception exception)
        {
            conflict = exception is NutritionConflictException;
            SetStatus(_status, Error(exception), "ErrorColor");
        }
        finally
        {
            _mutating = false;
            _flags.IsEnabled = _date.IsEnabled = true;
        }

        if (conflict)
        {
            await LoadAsync();
            SetStatus(_status, "The day flags changed elsewhere. Review the refreshed values before editing again.",
                NutritionLayout.Warning);
        }
    }
}
