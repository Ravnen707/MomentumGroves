using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Service.Supabase;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

internal sealed class PendingNutritionPage : ContentPage
{
    private readonly SupabaseNutritionStore _store;
    private readonly CollectionView _items = new() { SelectionMode = SelectionMode.Single };
    private readonly Label _status = Text("", true);
    private bool _visible;
    private bool _reviewing;
    private int _revision;

    /// <summary>
    /// Shows unsynchronized nutrition work separately from confirmed diary data.
    /// </summary>
    /// <param name="store">The account-scoped nutrition queue.</param>
    public PendingNutritionPage(SupabaseNutritionStore store)
    {
        _store = store;
        Title = "Pending changes";
        _items.ItemTemplate = new DataTemplate(CreateRow);
        _items.SelectionChanged += async (_, args) =>
        {
            if (args.CurrentSelection.FirstOrDefault() is PendingNutritionChange change)
            {
                _items.SelectedItem = null;
                await ReviewAsync(change);
            }
        };
        var layout = new Grid
            { Padding = 16, RowSpacing = 8, RowDefinitions = { new(GridLength.Auto), new(GridLength.Star) } };
        layout.Add(new VerticalStackLayout { Spacing = 8, Children = { _status, Action("Sync now", SyncAsync) } }, 0,
            0);
        layout.Add(_items, 0, 1);
        Content = layout;
    }

    /// <summary>
    /// Refreshes the list and listens for automatic replay while visible.
    /// </summary>
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _visible = true;
        _store.QueueChanged += OnQueueChanged;
        await RefreshAsync();
    }

    /// <summary>
    /// Removes the queue subscription when the page is no longer visible.
    /// </summary>
    protected override void OnDisappearing()
    {
        _visible = false;
        _store.QueueChanged -= OnQueueChanged;
        base.OnDisappearing();
    }

    /// <summary>
    /// Dispatches a background queue update to the UI thread.
    /// </summary>
    /// <param name="sender">The queue service.</param>
    /// <param name="args">The change notification.</param>
    private void OnQueueChanged(object? sender, EventArgs args)
    {
        MainThread.BeginInvokeOnMainThread(async () => await RefreshAsync());
    }

    /// <summary>
    /// Reads the durable queue without applying stale results.
    /// </summary>
    /// <returns>The refresh task.</returns>
    private async Task RefreshAsync()
    {
        var revision = ++_revision;
        try
        {
            var changes = await _store.PendingAsync();
            if (_visible && revision == _revision)
            {
                _items.ItemsSource = changes;
                SetStatus(_status,
                    changes.Count == 0
                        ? "No pending changes."
                        : $"{changes.Count} pending or unresolved. Tap a change to review it.",
                    changes.Count == 0 ? NutritionLayout.Muted : NutritionLayout.Warning);
            }
        }
        catch (Exception exception)
        {
            if (_visible && revision == _revision)
            {
                SetStatus(_status, Error(exception), "ErrorColor");
            }
        }
    }

    /// <summary>
    /// Schedules replay without waiting on the UI thread.
    /// </summary>
    /// <returns>A completed task after scheduling.</returns>
    private Task SyncAsync()
    {
        _store.StartSynchronization();
        SetStatus(_status,
            _store.IsOffline ? "Offline. Synchronization will resume when connected." : "Checking pending changes...");
        return Task.CompletedTask;
    }

    /// <summary>
    /// Shows the original draft and offers only explicit discard or retry decisions.
    /// </summary>
    /// <param name="change">The queued operation selected by the user.</param>
    /// <returns>The review task.</returns>
    private async Task ReviewAsync(PendingNutritionChange change)
    {
        if (_reviewing)
        {
            return;
        }

        _reviewing = true;
        try
        {
            var details = new PendingNutritionDetailPage(_store, change);
            await HomePage.PushSectionAsync(this, details);
        }
        finally
        {
            _reviewing = false;
        }
    }

    /// <summary>
    /// Creates a virtualized row for a queued nutrition change.
    /// </summary>
    /// <returns>The reusable queue row.</returns>
    private static View CreateRow()
    {
        var title = Text();
        title.SetBinding(Label.TextProperty, nameof(PendingNutritionChange.Label));
        var state = Text("", true);
        state.SetBinding(Label.TextProperty, nameof(PendingNutritionChange.State));
        var date = Text("", true);
        date.SetBinding(Label.TextProperty, nameof(PendingNutritionChange.Date));
        var row = new VerticalStackLayout
            { Padding = 12, Margin = new Thickness(0, 0, 0, 8), Children = { title, date, state } };
        row.SetDynamicResource(BackgroundColorProperty, "TrainingPanel");
        return row;
    }
}