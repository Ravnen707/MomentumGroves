using System.Collections.ObjectModel;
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
    private readonly TrainingCompletionSection? _completion;
    private readonly IDispatcherTimer? _completionWeekTimer;
    private Window? _completionWindow;
    private readonly Picker _groups = new() { Title = "Programme group" };
    private readonly CollectionView _programmes = new() { SelectionMode = SelectionMode.None };
    private readonly ObservableCollection<TrainingRow> _rows = [];
    private readonly Dictionary<string, WeightEdit> _pending = new();
    private readonly Dictionary<string, ImageSource?> _imageSources = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private CancellationTokenSource? _refresh, _images;
    private bool _visible, _bindingGroups, _writing, _reviewDrafts, _refreshAfterWrite;
    private int _accountRevision;
    private string? _selectedGroup;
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
        var refresh = Action("Refresh programmes");
        refresh.Clicked += async (_, _) => await RefreshFromButtonAsync();
        Title = "My programmes";
        _accountRevision = provider.AccountRevision;
        _groups.ItemDisplayBinding = new Binding(nameof(TrainingGroup.Name));
        _groups.SelectedIndexChanged += (_, _) =>
        {
            if (!_bindingGroups)
            {
                ShowGroup();
            }
        };
        _programmes.ItemsSource = _rows;
        if (store is SupabaseTrainingStore cloud)
        {
            _completion = new TrainingCompletionSection(cloud);
            _completionWeekTimer = Dispatcher.CreateTimer();
            _completionWeekTimer.Interval = TimeSpan.FromMinutes(1);
            _completionWeekTimer.Tick += async (_, _) => await _completion.RefreshIfWeekChangedAsync();
        }

        _programmes.ItemTemplate = new DataTemplate(() => CreateProgrammeCell());
        _programmes.Scrolled += (_, args) => LoadVisibleImages(args.FirstVisibleItemIndex, args.LastVisibleItemIndex);
        _discard.Clicked += async (_, _) => await DiscardConflictsAsync();
        _editor.Clicked += async (_, _) =>
        {
            if (_sync.IsConfigured)
            {
                await Navigation.PushAsync(new TrainingPage(_sync.EditorAddress));
            }
        };

        _discard.IsVisible = false;
        _editor.IsVisible = false;
        var header = new VerticalStackLayout
        {
            Spacing = 12,
            Children = { _status, refresh, _groups }
        };
        if (_completion is not null)
        {
            header.Children.Add(_completion);
        }
        header.Margin = new Thickness(0, 0, 0, 12);
        _programmes.Header = header;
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
        if (_completion is not null)
        {
            _completionWindow = Window;
            if (_completionWindow is not null)
            {
                _completionWindow.Resumed += RefreshCompletionOnResume;
            }

            _completionWeekTimer?.Start();
        }

        var completionRefresh = _completion?.ShowAsync() ?? Task.CompletedTask;
        var address = _provider.IsCloud ? null : _sync.CacheAddress;
        if (_accountRevision != _provider.AccountRevision || _pcAddress != address)
        {
            var preserveSelection = _pcAddress is null;
            _pcAddress = address;
            _accountRevision = _provider.AccountRevision;
            _state = new(null, []);
            _drafts.Clear();
            _pending.Clear();
            _imageSources.Clear();
            var selection = _selectedGroup;
            BindGroups([]);
            if (preserveSelection)
                _selectedGroup = selection;
        }

        foreach (var missing in _imageSources.Where(item => item.Value is null).Select(item => item.Key).ToList())
            _imageSources.Remove(missing);

        if (_writing)
        {
            _refreshAfterWrite = true;
            await completionRefresh;
            return;
        }

        LoadVisibleImages(_imageRange.First, _imageRange.Last);
        await Task.WhenAll(RefreshAsync(), completionRefresh);
    }

    /// <summary>
    /// Stops foreground refreshes and clears the completion section when leaving Training.
    /// </summary>
    protected override void OnDisappearing()
    {
        _visible = false;
        if (_completionWindow is not null)
        {
            _completionWindow.Resumed -= RefreshCompletionOnResume;
            _completionWindow = null;
        }

        _completionWeekTimer?.Stop();
        _completion?.Hide();
        _refresh?.Cancel();
        _images?.Cancel();
        base.OnDisappearing();
    }

    /// <summary>
    /// Refreshes the current week when the application returns to the foreground.
    /// </summary>
    /// <param name="sender">The application window.</param>
    /// <param name="args">The resume event.</param>
    private async void RefreshCompletionOnResume(object? sender, EventArgs args)
    {
        if (_completion is not null)
        {
            await _completion.RefreshAsync();
        }
    }

    /// <summary>
    /// Updates both the training list and weekly completion on an explicit refresh.
    /// </summary>
    /// <returns>The combined refresh task.</returns>
    private Task RefreshFromButtonAsync()
    {
        return Task.WhenAll(RefreshAsync(reviewDrafts: true), _completion?.RefreshAsync() ?? Task.CompletedTask);
    }

    /// <summary>
    /// Refreshes the active training group when no write is pending.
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
        var scope = CurrentScope;
        try
        {
            TrainingState state;
            await _refreshGate.WaitAsync(request.Token);
            try
            {
                state = await Task.Run(() => _store.ReadAsync(request.Token), request.Token);
            }
            finally
            {
                _refreshGate.Release();
            }

            if (request.IsCancellationRequested || !_visible || scope != CurrentScope)
            {
                return;
            }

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
            BindGroups(groups, pendingChanges);
            _editor.IsVisible = !_sync.UsesPrivateCertificate;
            _editor.IsEnabled = _sync.IsConfigured;
            ShowStatus();
            LoadVisibleImages(_imageRange.First, _imageRange.Last);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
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
            }
        }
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

        foreach (var missing in _imageSources.Where(item => item.Value is null).Select(item => item.Key)
                     .ToList())
        {
            _imageSources.Remove(missing);
        }
    }

    private void BindGroups(List<TrainingGroup> groups, IEnumerable<string>? changed = null)
    {
        _bindingGroups = true;
        try
        {
            _groups.IsVisible = groups.Count > 0;
            _groups.ItemsSource = groups;
            _groups.SelectedIndex =
                groups.Count == 0 ? -1 : Math.Max(0, groups.FindIndex(group => group.Id == _selectedGroup));
        }
        finally
        {
            _bindingGroups = false;
        }

        ShowGroup(changed);
    }

    private void IndexPending(IEnumerable<WeightEdit> pending)
    {
        _pending.Clear();
        foreach (var edit in pending)
            _pending.TryAdd(edit.ExerciseId, edit);
        _discard.IsVisible = _pending.Values.Any(edit => edit.Status is not null);
    }

    private void BeginWrite()
    {
        _writing = true;
        _refresh?.Cancel();
    }

    private (int Account, string? Address) CurrentScope =>
        (_provider.AccountRevision, _provider.IsCloud ? null : _sync.CacheAddress);

    private async Task EndWriteAsync((int Account, string? Address) scope)
    {
        _writing = false;
        var refresh = _refreshAfterWrite || scope != CurrentScope;
        _refreshAfterWrite = false;
        if (_visible && refresh)
            await RefreshAsync();
    }

    /// <summary>
    /// Describes programme availability for the active provider.
    /// </summary>
    /// <returns>The status shown when no operation message is supplied.</returns>
    private string ProgrammeStatus()
    {
        if (_provider.IsCloud)
        {
            return "Shared training programmes. The full editor still requires the PC.";
        }

        if (!_sync.IsConfigured)
        {
            return "Open More > PC Settings to pair and download your programmes.";
        }

        if (_state.Programmes is null)
        {
            return "Open More > PC Settings and tap Sync now to download your programmes.";
        }

        return _state.Programmes.Groups.Count == 0
            ? "No saved programmes yet. Create one in the full editor."
            : "Your programmes are saved on this phone.";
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
        }.OfType<string>());
    }

    /// <summary>
    /// Flattens the selected programmes into ordered headings and exercise rows.
    /// </summary>
    /// <param name="group">The selected group, if any.</param>
    /// <returns>The expected rows for the selected group.</returns>
    private static List<(string Title, string? Subtitle, Exercise? Exercise)> ProgrammeRows(TrainingGroup? group)
    {
        var rows = new List<(string Title, string? Subtitle, Exercise? Exercise)>();
        if (group is not null)
        {
            foreach (var programme in group.Programmes)
            {
                rows.Add((programme.Title, programme.Subtitle, null));
                foreach (var exercise in programme.Exercises)
                {
                    rows.Add((exercise.Name, null, exercise));
                }
            }
        }

        return rows;
    }

    /// <summary>
    /// Rebinds the selected programme group while retaining unchanged rows.
    /// </summary>
    /// <param name="changed">Exercise IDs whose pending status changed.</param>
    private void ShowGroup(IEnumerable<string>? changed = null)
    {
        var group = _groups.SelectedItem as TrainingGroup;
        var previousSelection = _selectedGroup;
        _selectedGroup = group?.Id;
        var rows = ProgrammeRows(group);

        if (previousSelection != _selectedGroup || rows.Count != _rows.Count ||
            !rows.Select(row => (row.Title, Id: row.Exercise?.Id))
                .SequenceEqual(_rows.Select(row => (row.Title, Id: row.Exercise?.Id))))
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
            return;
        }

        var changedIds = changed?.ToHashSet() ?? [];
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            if (row.Exercise is { } exercise)
            {
                if (exercise != _rows[index].Exercise || changedIds.Contains(exercise.Id))
                {
                    _rows[index] = CreateRow(exercise);
                }
            }
            else if (row.Subtitle != _rows[index].Subtitle)
            {
                _rows[index] = new(row.Title, row.Subtitle);
            }
        }
    }

    private TrainingRow CreateRow(Exercise exercise) => new(exercise.Name, null, exercise)
    {
        Picture = exercise.Image is { } reference ? _imageSources.GetValueOrDefault(reference) : null
    };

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
                    await MainThread.InvokeOnMainThreadAsync(() =>
                    {
                        ApplyImage(reference, path, token);
                    });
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
        if (!decimal.TryParse(entry.Text?.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var kg))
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
            var result = await Task.Run(() => _store.SaveWeightAsync(exercise.Id, kg, baseline), CancellationToken.None);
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
