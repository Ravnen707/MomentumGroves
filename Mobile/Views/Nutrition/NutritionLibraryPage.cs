using System.Collections.ObjectModel;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Service.Supabase;
using MomentumGroves.Mobile.ViewModels;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

internal sealed class NutritionLibraryPage : ContentPage
{
    private readonly NutritionLibraryViewModel _model;
    private readonly Func<object, Page> _editor;
    private readonly Entry _query = Field("Search library");
    private readonly Label _status = Text("", true);
    private readonly Button _more;
    private readonly CollectionView _results = new() { SelectionMode = SelectionMode.Single };
    private ObservableCollection<NutritionChoice> _matches = [];
    private CancellationTokenSource? _request;
    private CancellationTokenSource? _debounce;
    private bool _visible;


    /// <summary>
    /// Builds a paginated, searchable browser for a single library.
    /// </summary>
    /// <param name="store">The nutrition store.</param>
    /// <param name="kind">The library to browse.</param>
    /// <param name="editor">Creates a diary editor for a selected source.</param>
    public NutritionLibraryPage(SupabaseNutritionStore store, NutritionLibraryKind kind, Func<object, Page> editor)
    {
        _model = new(store, kind);
        _editor = editor;
        Title = kind switch { NutritionLibraryKind.Recipes => "Recipes", NutritionLibraryKind.Servings => "Saved servings", _ => "Food library" };
        _query.MaxLength = 200;
        _query.TextChanged += async (_, _) => await SearchAsync();
        _results.ItemsSource = _matches;
        _results.ItemTemplate = new DataTemplate(CreateRow);
        _results.SelectionChanged += async (_, args) =>
        {
            if (args.CurrentSelection.FirstOrDefault() is NutritionChoice choice)
            {
                _results.SelectedItem = null;
                await OpenDetailAsync(choice);
            }
        };
        _more = Action("Load more", LoadAsync);
        var layout = new Grid { Padding = 12, RowSpacing = 4, RowDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) } };
        var search = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 6 };
        search.Add(new NutritionIcon(NutritionSymbol.Search, 19), 0);
        _query.MinimumHeightRequest = 44;
        search.Add(_query, 1);
        _status.IsVisible = false;
        _status.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(Label.Text))
            {
                _status.IsVisible = !string.IsNullOrEmpty(_status.Text);
            }
        };
        layout.Add(new VerticalStackLayout { Spacing = 3, Children = { NutritionLayout.Surface(search, padding: 2), _status } }, 0, 0);
        layout.Add(_results, 0, 1);
        layout.Add(_more, 0, 2);
        Content = layout;
    }

    /// <summary>
    /// Loads the first page when a user opens this library.
    /// </summary>
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _visible = true;
        if (!_model.Loaded)
        {
            await LoadAsync();
        }
    }

    /// <summary>
    /// Cancels pending page, detail and search work when leaving.
    /// </summary>
    protected override void OnDisappearing()
    {
        _visible = false;
        _request?.Cancel();
        _debounce?.Cancel();
        base.OnDisappearing();
    }

    /// <summary>
    /// Fetches and appends one page on demand.
    /// </summary>
    /// <returns>The page load task.</returns>
    private async Task LoadAsync()
    {
        if (!_visible || _request is { IsCancellationRequested: false } || _model.Loaded && _model.NextCursor is null)
        {
            return;
        }

        using var request = new CancellationTokenSource();
        _request = request;
        _more.IsEnabled = false;
        SetStatus(_status, "Loading…");
        try
        {
            var (items, cursor) = await _model.ReadAsync(request.Token);
            if (request.IsCancellationRequested || !_visible)
            {
                return;
            }

            _model.Apply(cursor);
            foreach (var item in items)
            {
                _matches.Add(item);
            }
            _more.Text = "Load more";
            _more.IsVisible = cursor is not null;
            DescribeMatches();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // The browser was closed.
        }
        catch (Exception exception)
        {
            if (_visible && !request.IsCancellationRequested)
            {
                SetStatus(_status, Error(exception), "ErrorColor");
                _more.Text = "Retry";
                _more.IsVisible = true;
            }
        }
        finally
        {
            if (_request == request)
            {
                _request = null;
                _more.IsEnabled = true;
            }
        }
    }

    /// <summary>
    /// Debounces server-side search and starts at the first page of matching rows.
    /// </summary>
    /// <returns>The search task.</returns>
    private async Task SearchAsync()
    {
        var previous = _debounce;
        using var request = new CancellationTokenSource();
        _debounce = request;
        try
        {
            if (previous is not null)
            {
                await previous.CancelAsync();
                request.Token.ThrowIfCancellationRequested();
            }

            await Task.Delay(250, request.Token);
            if (_visible && !request.IsCancellationRequested)
            {
                var query = _query.Text?.Trim() ?? "";
                if (query == _model.Query)
                {
                    return;
                }
                var cancellation = _request?.CancelAsync() ?? Task.CompletedTask;
                _model.Reset(query);
                _matches = [];
                _results.ItemsSource = _matches;
                await Task.WhenAll(cancellation, LoadAsync());
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // A newer query replaced this search.
        }
        finally
        {
            if (_debounce == request)
            {
                _debounce = null;
            }
        }
    }

    /// <summary>
    /// Shows the current result availability without fetching additional pages.
    /// </summary>
    private void DescribeMatches()
    {
        SetStatus(_status, _matches.Count == 0 ? "No matching items." : "");
    }

    /// <summary>
    /// Fetches exact recipe or serving data only when its row is selected.
    /// </summary>
    /// <param name="choice">The selected item.</param>
    /// <returns>The detail request and navigation task.</returns>
    private async Task OpenDetailAsync(NutritionChoice choice)
    {
        if (_request is { IsCancellationRequested: false } || !_visible)
        {
            return;
        }

        using var request = new CancellationTokenSource();
        _request = request;
        SetStatus(_status, "Loading details…");
        try
        {
            var source = await _model.ReadDetailAsync(choice, request.Token);
            if (!_visible || request.IsCancellationRequested)
            {
                return;
            }

            if (source is null)
            {
                SetStatus(_status, "This item is no longer available.", NutritionLayout.Warning);
                return;
            }

            DescribeMatches();
            if (source is NutritionFood)
            {
                await Navigation.PushAsync(_editor(source));
            }
            else
            {
                await Navigation.PushAsync(new NutritionSourcePage(source, _editor));
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // The browser was closed.
        }
        catch (Exception exception)
        {
            if (_visible)
            {
                SetStatus(_status, Error(exception), "ErrorColor");
            }
        }
        finally
        {
            if (_request == request)
            {
                _request = null;
            }
        }
    }

    /// <summary>
    /// Creates a virtualized row bound to a single library item.
    /// </summary>
    /// <returns>The reusable row layout.</returns>
    private View CreateRow()
    {
        var title = Text();
        title.SetBinding(Label.TextProperty, nameof(NutritionChoice.Name));
        var details = Text("", true);
        details.SetBinding(Label.TextProperty, nameof(NutritionChoice.Details));
        title.FontAttributes = FontAttributes.Bold;
        var icon = new NutritionIcon(_model.Kind switch
        {
            NutritionLibraryKind.Recipes => NutritionSymbol.Recipe,
            NutritionLibraryKind.Servings => NutritionSymbol.Serving,
            _ => NutritionSymbol.Food
        });
        var arrow = new NutritionIcon(NutritionSymbol.Chevron, 13, NutritionLayout.Accent);
        var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 10 };
        row.Add(icon, 0);
        row.Add(new VerticalStackLayout { Spacing = 2, Children = { title, details } }, 1);
        row.Add(arrow, 2);
        var card = NutritionLayout.Surface(row);
        card.Margin = new Thickness(0, 0, 0, 5);
        return card;
    }
}
