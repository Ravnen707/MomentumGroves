using System.Collections.ObjectModel;
using MomentumGroves.Core.Training;
using MomentumGroves.Mobile.ViewModels;
using MomentumGroves.Mobile.Views.Nutrition;
using MomentumGroves.Mobile.Data.Supabase;
using System.Globalization;
using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Service;
using static MomentumGroves.Mobile.DTO.TrainingData;

namespace MomentumGroves.Mobile.Views;

public sealed class OfflineTrainingPage : ContentPage
{
    private readonly TrainingSyncService _sync;
    private readonly ITrainingStore _store;
    private readonly DataProvider _provider;
    private readonly TrainingCompletionSection _completion;
    private readonly IDispatcherTimer _completionWeekTimer;
    private Window? _completionWindow;
    private readonly TrainingProgrammeSelection _selection = new();
    private readonly Button _selector = Action("Select programme ▾");
    private readonly VerticalStackLayout _options = new() { Spacing = 4, IsVisible = false };
    private readonly Label _week = NutritionControls.Text("", true);
    private readonly CollectionView _programmes = new() { SelectionMode = SelectionMode.None };
    private readonly ObservableCollection<TrainingRow> _rows = [];
    private readonly Dictionary<string, WeightEdit> _pending = new();
    private readonly Dictionary<string, ImageSource?> _imageSources = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private CancellationTokenSource? _refresh, _images;
    private int _visibilityRevision;
    private bool _visible, _opening, _writing, _reviewDrafts, _refreshAfterWrite;
    private int _accountRevision;
    private string? _displayedId;
    private string? _pcAddress;
    private IReadOnlyList<string> _requestedImages = [];
    private (int First, int Last) _imageRange = (-1, -1);

    private sealed class TrainingRow(string title, string? subtitle, Exercise? exercise = null) : BindableObject
    {
        public string Title { get; } = title;
        public string? Subtitle { get; } = subtitle;
        public Exercise? Exercise { get; } = exercise;

        public static readonly BindableProperty PictureProperty = BindableProperty.Create(
            nameof(Picture), typeof(ImageSource), typeof(TrainingRow));

        public ImageSource? Picture
        {
            get => (ImageSource?)GetValue(PictureProperty);
            set => SetValue(PictureProperty, value);
        }
    }

    private readonly Label _status = Text("", color: Nutrition.NutritionLayout.Muted);
    private readonly Button _discard = Action("Discard unresolved phone edits", destructive: true);
    private readonly Button _editor = Action("Open full editor (online)");
    private readonly Dictionary<string, (string Text, decimal BaseKg)> _drafts = new();
    private TrainingState _state = new(null, []);

    /// <summary>
    /// Creates the mobile Training page for the active data provider.
    /// </summary>
    /// <param name="sync">The standalone PC sync service.</param>
    /// <param name="store">The active training store.</param>
    /// <param name="provider">The active provider and account scope.</param>
    public OfflineTrainingPage(TrainingSyncService sync, ITrainingStore store, DataProvider provider)
    {
        _sync = sync;
        _store = store;
        _provider = provider;
        Title = "Training programmes";
        _accountRevision = provider.AccountRevision;
        _selector.Clicked += async (_, _) => await ToggleProgrammesAsync();
        _status.IsVisible = false;
        _status.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(Label.Text))
            {
                _status.IsVisible = !string.IsNullOrEmpty(_status.Text);
            }
        };
        _programmes.ItemsSource = _rows;
        _completion = new TrainingCompletionSection(store as SupabaseTrainingStore);
        var date = new DatePicker { Date = DateTime.Today, MaximumDate = DateTime.Today, IsVisible = store is SupabaseTrainingStore };
        SemanticProperties.SetDescription(date, "Training completion date");
        date.DateSelected += async (_, _) =>
        {
            _completion.SelectedDate = date.Date == DateTime.Today ? null : DateOnly.FromDateTime(date.Date);
            await UpdateWeekAsync();
        };
        _completion.CompletionChanged += (_, _) => UpdateOptions();
        _completionWeekTimer = Dispatcher.CreateTimer();
        _completionWeekTimer.Interval = TimeSpan.FromMinutes(1);
        _completionWeekTimer.Tick += async (_, _) =>
        {
            date.MaximumDate = DateTime.Today;
            if (_completion.SelectedDate == null && date.Date != DateTime.Today)
            {
                date.Date = DateTime.Today;
            }

            await UpdateWeekAsync();
        };

        _programmes.ItemTemplate = new DataTemplate(() => CreateProgrammeCell());
        _programmes.Scrolled += (_, args) => LoadVisibleImages(args.FirstVisibleItemIndex, args.LastVisibleItemIndex);
        _discard.Clicked += async (_, _) => await DiscardConflictsAsync();
        _editor.Clicked += async (_, _) =>
        {
            if (_sync.IsConfigured)
            {
                await HomePage.PushSectionAsync(this, new TrainingPage(_sync.EditorAddress));
            }
        };

        _discard.IsVisible = false;
        _editor.IsVisible = false;
        _programmes.Header = new VerticalStackLayout
        {
            Spacing = 8, Margin = new Thickness(0, 0, 0, 12),
            Children = { date, _week, _selector, _options, _completion, _status }
        };
        _programmes.Footer = new VerticalStackLayout { Spacing = 12, Children = { _discard, _editor } };
        Content = new Grid { Padding = 16, Children = { _programmes } };
    }

    /// <summary>
    /// Binds each recycled programme cell to a heading or exercise card.
    /// </summary>
    /// <returns>The cell used by the training collection.</returns>
    private ContentView CreateProgrammeCell()
    {
        var cell = new ContentView { Margin = new Thickness(0, 0, 0, 8) };
        cell.BindingContextChanged += (_, _) =>
        {
            if (cell.BindingContext is TrainingRow row)
            {
                cell.Content = row.Exercise is { } exercise
                    ? ExerciseCard(row, exercise)
                    : new VerticalStackLayout
                    {
                        Spacing = 4,
                        Children =
                        {
                            Text(row.Title, 20),
                            Subtitle(row.Subtitle)
                        }
                    };
            }
            else
            {
                cell.Content = null;
            }
        };
        return cell;
    }

    /// <summary>
    /// Confirms conflict removal and refreshes the affected rows for the current account.
    /// </summary>
    /// <returns>The discard and deferred refresh task.</returns>
    private async Task DiscardConflictsAsync()
    {
        if (_writing || !await DisplayAlert("Discard unresolved weights?",
                "Unresolved phone edits will be discarded.",
                "Discard", "Cancel") || !_visible || _writing)
        {
            return;
        }

        var scope = CurrentScope;
        BeginWrite();
        try
        {
            var oldPending = _pending.Keys.ToArray();
            var pending = await Task.Run(_store.DiscardConflictsAsync, CancellationToken.None);
            if (scope == CurrentScope)
            {
                IndexPending(pending);
                UpdateRows(oldPending.Concat(_pending.Keys));
                ShowStatus();
            }
        }
        catch (Exception)
        {
            if (_visible && scope == CurrentScope)
            {
                _status.Text = "Couldn't update the training data on this phone.";
            }
        }
        finally
        {
            await EndWriteAsync(scope);
        }
    }

    /// <summary>
    /// Loads the visible training data and subscribes to foreground refreshes.
    /// </summary>
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _visible = true;
        SubscribeToWeekChanges();
        ResetChangedScope();
        RetryMissingImages();
        var completionRefresh = _completion.ShowAsync();
        if (_writing)
        {
            _refreshAfterWrite = true;
            await completionRefresh;
            return;
        }

        LoadVisibleImages(_imageRange.First, _imageRange.Last);
        await Task.WhenAll(RefreshAsync(), completionRefresh);
    }

    /// <summary>Tracks the local calendar while the programme page is visible.</summary>
    private void SubscribeToWeekChanges()
    {
        _completionWindow = Window;
        if (_completionWindow is not null)
        {
            _completionWindow.Resumed += RefreshCompletionOnResume;
        }

        _completionWeekTimer.Start();
        UpdateWeekLabel();
    }

    /// <summary>Clears rows and drafts when switching accounts or paired PCs.</summary>
    private void ResetChangedScope()
    {
        var address = _provider.IsCloud ? null : _sync.CacheAddress;
        if (_accountRevision != _provider.AccountRevision || _pcAddress != address)
        {
            _pcAddress = address;
            _accountRevision = _provider.AccountRevision;
            _state = new(null, []);
            _drafts.Clear();
            _pending.Clear();
            _imageSources.Clear();
            _options.Children.Clear();
            _discard.IsVisible = false;
            _status.Text = "";
            BindProgrammes([]);
        }
    }

    /// <summary>Allows missing images to be requested again after refresh.</summary>
    private void RetryMissingImages()
    {
        foreach (var missing in _imageSources.Where(item => item.Value is null).Select(item => item.Key).ToList())
        {
            _imageSources.Remove(missing);
        }
    }

    /// <summary>
    /// Stops foreground refreshes and clears the completion section when leaving Training.
    /// </summary>
    protected override void OnDisappearing()
    {
        _visible = false;
        _visibilityRevision++;
        if (_completionWindow is not null)
        {
            _completionWindow.Resumed -= RefreshCompletionOnResume;
            _completionWindow = null;
        }

        _completionWeekTimer.Stop();
        _options.IsVisible = false;
        _completion.Hide();
        _refresh?.Cancel();
        _images?.Cancel();
        base.OnDisappearing();
    }

    /// <summary>
    /// Refreshes the selected week when the application returns to the foreground.
    /// </summary>
    /// <param name="sender">The application window.</param>
    /// <param name="args">The resume event.</param>
    private async void RefreshCompletionOnResume(object? sender, EventArgs args)
    {
        UpdateWeekLabel();
        await _completion.RefreshAsync();
    }

    /// <summary>Displays the existing Monday to Sunday training interval.</summary>
    private void UpdateWeekLabel()
    {
        var start = TrainingWeek.Start(_completion.Day);
        _week.Text = $"{start:ddd, d MMM} – {start.AddDays(6):ddd, d MMM}";
    }

    /// <summary>Refreshes completion for the selected date and week.</summary>
    /// <returns>The completion read if required.</returns>
    private Task UpdateWeekAsync()
    {
        UpdateWeekLabel();
        return _completion.RefreshIfWeekChangedAsync();
    }

    /// <summary>Refreshes the programme and weekly snapshots before expanding the dropdown.</summary>
    /// <returns>The combined read and dropdown update.</returns>
    private async Task ToggleProgrammesAsync()
    {
        if (_options.IsVisible)
        {
            _options.IsVisible = false;
            return;
        }

        if (!_visible || _opening || _writing || _refresh != null)
        {
            return;
        }

        var revision = _visibilityRevision;
        _opening = true;
        _selector.IsEnabled = false;
        try
        {
            UpdateWeekLabel();
            await Task.WhenAll(RefreshAsync(reviewDrafts: true), _completion.RefreshAsync());
            if (_visible && revision == _visibilityRevision && !_writing && _selection.Items.Count > 0)
            {
                _options.IsVisible = true;
                UpdateOptions();
            }
        }
        finally
        {
            _opening = false;
            _selector.IsEnabled = !_writing && _refresh == null;
        }
    }

    /// <summary>
    /// Refreshes the available programmes when no write is pending.
    /// </summary>
    /// <param name="reviewDrafts">Whether to refresh draft baselines and retry missing pictures.</param>
    /// <returns>The guarded refresh task.</returns>
    private async Task RefreshAsync(bool reviewDrafts = false)
    {
        if (!_visible || _writing)
        {
            return;
        }

        _reviewDrafts |= reviewDrafts;
        if (_refresh is { IsCancellationRequested: false })
        {
            return;
        }

        using var request = new CancellationTokenSource();
        _refresh = request;
        _selector.IsEnabled = false;
        var scope = CurrentScope;
        try
        {
            var state = await ReadProgrammesAsync(request.Token);
            if (request.IsCancellationRequested || !_visible || scope != CurrentScope)
            {
                return;
            }

            ApplyProgrammes(state);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // Leaving the page or saving a weight superseded this read.
        }
        catch (Exception exception)
        {
            if (!request.IsCancellationRequested && _visible && scope == CurrentScope)
            {
                _status.Text = exception is DataStoreException ? exception.Message : "Couldn't load training data.";
            }
        }
        finally
        {
            if (_refresh == request)
            {
                _refresh = null;
                _selector.IsEnabled = !_opening && !_writing;
            }
        }
    }

    /// <summary>Serializes provider reads and rejects incomplete snapshots before replacing the current list.</summary>
    /// <param name="token">Cancels a superseded read.</param>
    /// <returns>The provider snapshot including pending weights.</returns>
    /// <exception cref="DataStoreException">The provider returned an incomplete programme list.</exception>
    private async Task<TrainingState> ReadProgrammesAsync(CancellationToken token)
    {
        await _refreshGate.WaitAsync(token);
        try
        {
            var state = await Task.Run(() => _store.ReadAsync(token), token);
            var groups = state.Programmes?.Groups;
            if (groups == null && (_provider.IsCloud || state.Programmes != null) ||
                groups?.Any(group =>
                    group?.Programmes == null || group.Programmes.Any(item => item?.Exercises == null)) == true)
            {
                throw new DataStoreException("Incomplete programme list. Open the dropdown to retry.");
            }

            return state;
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    /// <summary>Reconciles pending weights and displays the selected programme from the latest read.</summary>
    /// <param name="state">The current provider's training snapshot.</param>
    private void ApplyProgrammes(TrainingState state)
    {
        var groups = state.Programmes?.Groups ?? [];
        if (_reviewDrafts)
        {
            RefreshDrafts(groups);
        }

        _reviewDrafts = false;
        var previousPending = new Dictionary<string, WeightEdit>(_pending);
        _state = state;
        IndexPending(state.Pending);
        var pendingChanges = previousPending.Keys.Concat(_pending.Keys).Distinct()
            .Where(id => previousPending.GetValueOrDefault(id) != _pending.GetValueOrDefault(id));
        BindProgrammes(groups, pendingChanges);
        _editor.IsVisible = !_sync.UsesPrivateCertificate;
        _editor.IsEnabled = _sync.IsConfigured;
        ShowStatus();
        LoadVisibleImages(_imageRange.First, _imageRange.Last);
    }

    /// <summary>
    /// Rebases unsaved weights and clears missing pictures for the next load.
    /// </summary>
    /// <param name="groups">The refreshed programme groups.</param>
    private void RefreshDrafts(IEnumerable<TrainingGroup> groups)
    {
        foreach (var exercise in groups.SelectMany(group => group.Programmes)
                     .SelectMany(programme => programme.Exercises))
        {
            if (_drafts.TryGetValue(exercise.Id, out var draft))
            {
                _drafts[exercise.Id] = (draft.Text, exercise.Kg);
            }
        }

        RetryMissingImages();
    }

    /// <summary>Restores selection against the refreshed provider snapshot.</summary>
    /// <param name="groups">The available programme groups.</param>
    /// <param name="changed">Exercises whose pending weight status changed.</param>
    private void BindProgrammes(List<TrainingGroup> groups, IEnumerable<string>? changed = null)
    {
        var scope = _provider.IsCloud
            ? "cloud." + Preferences.Default.Get(DataProvider.ProjectUrlKey, "")
            : "pc." + _pcAddress;
        _selection.Refresh(groups, scope);
        ShowProgramme(changed);
        UpdateOptions();
    }

    /// <summary>Reuses dropdown controls and updates names and confirmed weekly checkmarks by index.</summary>
    private void UpdateOptions()
    {
        if (!_options.IsVisible)
        {
            return;
        }

        while (_options.Children.Count > _selection.Items.Count)
        {
            _options.Children.RemoveAt(_options.Children.Count - 1);
        }

        for (var index = 0; index < _selection.Items.Count; index++)
        {
            if (index == _options.Children.Count)
            {
                var choice = index;
                var button = Action("");
                button.Clicked += (_, _) => ChooseProgramme(choice);
                _options.Children.Add(button);
            }

            var programme = _selection.Items[index];
            var completed = _completion.IsCompleted(programme.Id);
            var title = ProgrammeTitle(programme);
            ((Button)_options.Children[index]).Text = completed ? $"✓ {title}" : title;
        }
    }

    /// <summary>Closes the dropdown and displays the selected programme without changing completion.</summary>
    /// <param name="index">The chosen programme position.</param>
    private void ChooseProgramme(int index)
    {
        if (!_visible || !_options.IsVisible || _writing || index >= _selection.Items.Count)
        {
            return;
        }

        _options.IsVisible = false;
        _selection.Select(index);
        ShowProgramme();
    }

    private void IndexPending(IEnumerable<WeightEdit> pending)
    {
        _pending.Clear();
        foreach (var edit in pending)
            _pending.TryAdd(edit.ExerciseId, edit);
        _discard.IsVisible = _pending.Values.Any(edit => edit.Status is not null);
    }

    /// <summary>Prevents programme changes while a weight mutation is pending.</summary>
    private void BeginWrite()
    {
        _writing = true;
        _options.IsVisible = false;
        _selector.IsEnabled = false;
        _refresh?.Cancel();
    }

    private (int Account, string? Address) CurrentScope =>
        (_provider.AccountRevision, _provider.IsCloud ? null : _sync.CacheAddress);

    /// <summary>Restores programme selection and handles any deferred read.</summary>
    /// <param name="scope">The provider that initiated the write.</param>
    /// <returns>The deferred refresh task when needed.</returns>
    private async Task EndWriteAsync((int Account, string? Address) scope)
    {
        _writing = false;
        _selector.IsEnabled = !_opening && _refresh == null;
        var refresh = _refreshAfterWrite || scope != CurrentScope;
        _refreshAfterWrite = false;
        if (_visible && refresh)
        {
            await RefreshAsync();
        }
    }

    /// <summary>
    /// Describes programme availability for the active provider.
    /// </summary>
    /// <returns>The status shown when no operation message is supplied.</returns>
    private string ProgrammeStatus()
    {
        if (_provider.IsCloud)
        {
            return _selection.Items.Count == 0 ? "No programmes available." : "";
        }

        if (!_sync.IsConfigured)
        {
            return "Open More > PC Settings to pair and download your programmes.";
        }

        if (_state.Programmes is null)
        {
            return "Open More > PC Settings and tap Sync now to download your programmes.";
        }

        return _selection.Items.Count == 0
            ? "No saved programmes yet. Create one in the full editor."
            : "";
    }

    /// <summary>
    /// Displays the programme status and outstanding weight changes.
    /// </summary>
    /// <param name="message">An optional operation message.</param>
    private void ShowStatus(string? message = null)
    {
        var pending = _pending.Values.Count(edit => edit.Status is null);
        var conflicts = _pending.Count - pending;
        _status.Text = string.Join("\n", new[]
        {
            message ?? ProgrammeStatus(),
            pending > 0 ? $"Weight changes waiting to sync: {pending}." : null,
            conflicts > 0 ? $"Weights to review: {conflicts}. The PC changed or removed these exercises." : null
        }.OfType<string>().Where(text => text.Length > 0));
    }

    /// <summary>Displays the Danish default title in English without renaming the stored programme.</summary>
    /// <param name="programme">Programme shown in the selector or heading.</param>
    /// <returns>The English default or the original custom title.</returns>
    private static string ProgrammeTitle(Programme programme)
    {
        return string.Equals(programme.Title?.Trim(), "Nyt program", StringComparison.OrdinalIgnoreCase)
            ? "New programme" : programme.Title;
    }

    /// <summary>
    /// Builds the selected programme heading followed by its exercises in stored order.
    /// </summary>
    /// <param name="programme">The selected programme, if available.</param>
    /// <returns>The visible programme rows.</returns>
    private static List<(string Title, string? Subtitle, Exercise? Exercise)> ProgrammeRows(Programme? programme)
    {
        var rows = new List<(string Title, string? Subtitle, Exercise? Exercise)>();
        if (programme == null)
        {
            return rows;
        }

        var count = programme.Exercises.Count;
        var summary = count == 1 ? "1 exercise" : $"{count} exercises";
        var description = string.IsNullOrWhiteSpace(programme.Subtitle) ? summary : $"{programme.Subtitle}\n{summary}";
        rows.Add((ProgrammeTitle(programme), description, null));
        foreach (var exercise in programme.Exercises)
        {
            rows.Add((exercise.Name, null, exercise));
        }

        return rows;
    }

    /// <summary>Updates the selection and reuses unchanged exercise cards.</summary>
    /// <param name="changed">Exercise IDs whose pending status changed.</param>
    private void ShowProgramme(IEnumerable<string>? changed = null)
    {
        var programme = _selection.Selected;
        _selector.Text = programme == null ? "Select programme ▾" : $"{ProgrammeTitle(programme)} ▾";
        _completion.SelectProgramme(programme?.Id);
        var previousSelection = _displayedId;
        _displayedId = programme?.Id;
        var rows = ProgrammeRows(programme);

        if (previousSelection != _displayedId || rows.Count != _rows.Count ||
            !rows.Select(row => row.Exercise?.Id).SequenceEqual(_rows.Select(row => row.Exercise?.Id)))
        {
            ReplaceProgrammeRows(rows);
            return;
        }

        var changedIds = changed?.ToHashSet() ?? [];
        for (var index = 0; index < rows.Count; index++)
        {
            RefreshProgrammeRow(index, rows[index], changedIds);
        }
    }

    /// <summary>Rebinds the full list when the programme or exercise order changes.</summary>
    /// <param name="rows">The selected programme's heading and exercises.</param>
    private void ReplaceProgrammeRows(IEnumerable<(string Title, string? Subtitle, Exercise? Exercise)> rows)
    {
        _images?.Cancel();
        _imageRange = (-1, -1);
        _programmes.ItemsSource = null;
        _rows.Clear();
        foreach (var row in rows)
        {
            _rows.Add(row.Exercise is { } exercise ? CreateRow(exercise) : new(row.Title, row.Subtitle));
        }

        _programmes.ItemsSource = _rows;
        LoadVisibleImages(0, 5);
    }

    /// <summary>Replaces only a changed exercise or heading in the current programme.</summary>
    /// <param name="index">The existing row position.</param>
    /// <param name="row">The latest programme data.</param>
    /// <param name="changedIds">Exercises with a changed pending status.</param>
    private void RefreshProgrammeRow(int index, (string Title, string? Subtitle, Exercise? Exercise) row,
        HashSet<string> changedIds)
    {
        var current = _rows[index];
        if (row.Exercise is { } exercise && (exercise != current.Exercise || changedIds.Contains(exercise.Id)))
        {
            _rows[index] = CreateRow(exercise);
        }
        else if (row.Exercise == null && (row.Title != current.Title || row.Subtitle != current.Subtitle))
        {
            _rows[index] = new(row.Title, row.Subtitle);
        }
    }

    /// <summary>Builds an exercise row using the cached picture when available.</summary>
    /// <param name="exercise">The exercise to display.</param>
    /// <returns>The bound exercise row.</returns>
    private TrainingRow CreateRow(Exercise exercise)
    {
        return new TrainingRow(exercise.Name, null, exercise)
        {
            Picture = exercise.Image is { } reference ? _imageSources.GetValueOrDefault(reference) : null
        };
    }

    private void UpdateRows(IEnumerable<string> changed, Exercise? updated = null)
    {
        var ids = changed.ToHashSet();
        for (var index = 0; index < _rows.Count; index++)
        {
            if (_rows[index].Exercise is { } exercise && ids.Contains(exercise.Id))
                _rows[index] = CreateRow(updated?.Id == exercise.Id ? updated : exercise);
        }
    }

    /// <summary>
    /// Starts a replacement image request when the visible rows need different images.
    /// </summary>
    /// <param name="first">The first visible row index.</param>
    /// <param name="last">The last visible row index.</param>
    private void LoadVisibleImages(int first, int last)
    {
        if (!_visible || first < 0 || last < first || first >= _rows.Count)
        {
            return;
        }

        last = Math.Min(last, _rows.Count - 1);
        _imageRange = (first, last);
        var references = _rows.Skip(first).Take(last - first + 1)
            .Select(row => row.Exercise?.Image).OfType<string>()
            .Distinct(StringComparer.Ordinal).Where(reference => !_imageSources.ContainsKey(reference)).ToList();
        if (_images is { IsCancellationRequested: false } && references.All(_requestedImages.Contains))
        {
            return;
        }

        _images?.Cancel();
        if (references.Count == 0)
        {
            return;
        }

        _requestedImages = references;
        // Image downloads must not delay scrolling or programme refreshes.
        _ = LoadImagesAsync(references).ContinueWith(ReportImageFailure, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }

    /// <summary>
    /// Records unexpected image task failures without exception messages, file paths or account data.
    /// </summary>
    /// <param name="task">The faulted viewport image task.</param>
    private static void ReportImageFailure(Task task)
    {
        foreach (var error in task.Exception!.Flatten().InnerExceptions)
        {
            var stack = new System.Diagnostics.StackTrace(error, false);
            System.Diagnostics.Trace.TraceError($"Training image failure: {error.GetType().FullName} {stack}");
        }
    }

    /// <summary>
    /// Loads optional exercise pictures and observes failures independently of programme updates.
    /// </summary>
    /// <param name="references">The missing image references for this viewport.</param>
    /// <returns>The image loading and UI update task.</returns>
    private async Task LoadImagesAsync(IReadOnlyList<string> references)
    {
        using var request = new CancellationTokenSource();
        _images = request;
        try
        {
            await Parallel.ForEachAsync(references,
                new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = request.Token },
                async (reference, token) =>
                {
                    var path = _store is SupabaseTrainingStore cloud
                        ? await cloud.GetImageAsync(reference, token)
                        : _sync.CachedImage(reference);
                    await MainThread.InvokeOnMainThreadAsync(() => { ApplyImage(reference, path, token); });
                });
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                              HttpRequestException)
        {
            System.Diagnostics.Trace.WriteLine($"Training image unavailable: {exception.GetType().Name}");
        }
        finally
        {
            if (_images == request)
            {
                _images = null;
            }
        }
    }

    /// <summary>
    /// Updates the image cache and matching rows while the page still accepts the result.
    /// </summary>
    /// <param name="reference">The exercise image identifier.</param>
    /// <param name="path">The local image path, or null when unavailable.</param>
    /// <param name="token">The cancellation token for the visible image batch.</param>
    private void ApplyImage(string reference, string? path, CancellationToken token)
    {
        if (token.IsCancellationRequested || !_visible)
        {
            return;
        }

        var source = path is null ? null : ImageSource.FromFile(path);
        _imageSources[reference] = source;
        foreach (var row in _rows.Where(row => row.Exercise?.Image == reference))
        {
            row.Picture = source;
        }
    }

    /// <summary>
    /// Saves the displayed weight against its captured baseline and refreshes the active account.
    /// </summary>
    /// <param name="exercise">The displayed exercise.</param>
    /// <param name="edit">The pending edit when the card was rendered.</param>
    /// <param name="entry">The weight field.</param>
    /// <param name="save">The button disabled during the write.</param>
    /// <returns>The write and deferred refresh task.</returns>
    private async Task SaveExerciseWeightAsync(Exercise exercise, WeightEdit? edit, Entry entry, Button save)
    {
        if (_writing)
        {
            return;
        }

        if (!ExerciseWeight.TryParse(entry.Text, out var kg))
        {
            await DisplayAlert("Invalid weight", "Enter a weight of zero or more kilograms.", "OK");
            return;
        }

        var scope = CurrentScope;
        BeginWrite();
        save.IsEnabled = false;
        entry.IsEnabled = false;
        try
        {
            var baseline = edit?.Status != "conflict" && _drafts.TryGetValue(exercise.Id, out var input)
                ? input.BaseKg
                : exercise.Kg;
            var result = await Task.Run(() => _store.SaveWeightAsync(exercise.Id, kg, baseline),
                CancellationToken.None);
            if (scope != CurrentScope)
            {
                return;
            }

            ApplySavedWeight(exercise, result);
        }
        catch (DataStoreException exception)
        {
            if (_visible && scope == CurrentScope)
            {
                _status.Text = exception.Message;
            }
        }
        catch (Exception)
        {
            if (_visible && scope == CurrentScope)
            {
                _status.Text = "Couldn't complete the weight update. Check the saved weight and try again.";
            }
        }
        finally
        {
            entry.IsEnabled = true;
            save.IsEnabled = true;
            await EndWriteAsync(scope);
        }
    }

    /// <summary>
    /// Updates every instance of the exercise and reconciles the displayed pending edits.
    /// </summary>
    /// <param name="exercise">The exercise that was saved.</param>
    /// <param name="result">The store acknowledgement and pending edits.</param>
    private void ApplySavedWeight(Exercise exercise, WeightSave result)
    {
        _drafts.Remove(exercise.Id);
        var programmeKg = result.ProgrammeKg ?? result.Kg;
        var updated = exercise with { Kg = programmeKg };
        foreach (var programme in _state.Programmes?.Groups.SelectMany(group => group.Programmes) ?? [])
        {
            var index = programme.Exercises.FindIndex(item => item.Id == exercise.Id);
            if (index >= 0)
            {
                programme.Exercises[index] = programme.Exercises[index] with { Kg = programmeKg };
            }
        }

        if (result.Pending is { } pending)
        {
            var oldPending = new Dictionary<string, WeightEdit>(_pending);
            IndexPending(pending);
            UpdateRows(oldPending.Keys.Concat(_pending.Keys)
                .Where(id => oldPending.GetValueOrDefault(id) != _pending.GetValueOrDefault(id))
                .Append(exercise.Id), updated);
        }
        else
        {
            UpdateRows([exercise.Id], updated);
        }

        ShowStatus(_provider.TrainingSaved);
    }

    /// <summary>
    /// Builds an exercise card with an optional image and weight editor.
    /// </summary>
    /// <param name="model">The row supplying the picture binding.</param>
    /// <param name="exercise">The exercise to display.</param>
    /// <returns>The card for the programme list.</returns>
    private Border ExerciseCard(TrainingRow model, Exercise exercise)
    {
        var cardio = exercise.Type == "cardio";
        var content = new VerticalStackLayout { Spacing = 6 };
        content.Children.Add(Text(exercise.Name, 17));
        if (exercise.Image is not null)
        {
            var picture = new Image
                { HeightRequest = 140, Aspect = Aspect.AspectFit, IsVisible = model.Picture is not null };
            picture.SetBinding(Image.SourceProperty, new Binding(nameof(TrainingRow.Picture), source: model));
            picture.SetBinding(IsVisibleProperty, new Binding(nameof(TrainingRow.Picture), source: model,
                converter: PictureVisibility.Instance));
            content.Children.Add(picture);
        }

        content.Children.Add(Text(cardio ? $"{exercise.Minutes} min" : $"{exercise.Sets} sets · {exercise.Reps} reps",
            color: Nutrition.NutritionLayout.Muted));
        if (!string.IsNullOrWhiteSpace(exercise.Description))
        {
            content.Children.Add(Text(exercise.Description, color: Nutrition.NutritionLayout.Muted));
        }

        if (!cardio)
        {
            var edit = _pending.GetValueOrDefault(exercise.Id);
            var entry = new Entry
            {
                Text = _drafts.TryGetValue(exercise.Id, out var draft)
                    ? draft.Text
                    : (edit?.Kg ?? exercise.Kg).ToString(CultureInfo.CurrentCulture),
                Keyboard = Keyboard.Numeric,
            };
            SemanticProperties.SetDescription(entry, $"Weight in kilograms for {exercise.Name}");
            entry.TextChanged += (_, args) =>
            {
                var baseline = _drafts.TryGetValue(exercise.Id, out var previous) ? previous.BaseKg : exercise.Kg;
                _drafts[exercise.Id] = (args.NewTextValue ?? "", baseline);
            };
            var save = Action(edit?.Status == "conflict" ? "Save this weight" : "Save weight");
            if (edit?.Status == "conflict")
            {
                content.Children.Add(Text($"PC weight: {exercise.Kg} kg. Save this weight to replace it.",
                    color: Nutrition.NutritionLayout.Warning));
            }
            else if (_provider.IsCloud && _drafts.ContainsKey(exercise.Id))
            {
                content.Children.Add(Text($"Saved weight: {exercise.Kg} kg", color: Nutrition.NutritionLayout.Warning));
            }

            save.Clicked += async (_, _) => await SaveExerciseWeightAsync(exercise, edit, entry, save);
            content.Children.Add(Nutrition.NutritionLayout.Input("Weight", entry, "kg"));
            content.Children.Add(save);
        }

        return new Border
        {
            Padding = 12,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 10 },
            Content = content
        };
    }

    private sealed class PictureVisibility : IValueConverter
    {
        public static readonly PictureVisibility Instance = new();

        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is not null;

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    /// <summary>Styles a programme subtitle and hides empty text.</summary>
    /// <param name="value">The programme subtitle.</param>
    /// <returns>The muted subtitle label.</returns>
    private static Label Subtitle(string? value)
    {
        var label = Text(value ?? "", color: Nutrition.NutritionLayout.Muted);
        label.IsVisible = !string.IsNullOrWhiteSpace(value);
        return label;
    }

    /// <summary>Creates a themed training label.</summary>
    /// <param name="value">The displayed text.</param>
    /// <param name="size">The label font size.</param>
    /// <param name="color">Optional status colour.</param>
    /// <returns>The configured label.</returns>
    private static Label Text(string value, double size = 14, string? color = null)
    {
        var label = new Label { Text = value, FontSize = size };
        label.SetDynamicResource(Label.TextColorProperty, color ?? Nutrition.NutritionLayout.Ink);
        return label;
    }

    /// <summary>Creates a training action with a wrapping label.</summary>
    /// <param name="value">The action name.</param>
    /// <param name="destructive">Whether the action discards unsaved work.</param>
    /// <returns>The themed training button.</returns>
    private static Button Action(string value, bool destructive = false)
    {
        var button = new Button
        {
            Text = value,
            MinimumHeightRequest = 48, LineBreakMode = LineBreakMode.WordWrap
        };
        Nutrition.NutritionLayout.StyleAction(button, destructive: destructive);
        return button;
    }
}
