using System.Collections.ObjectModel;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.ViewModels;
using MomentumGroves.Core.Nutrition;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

internal sealed partial class NutritionLibraryPage : ContentPage
{
    private readonly NutritionLibraryViewModel _model;
    private readonly Func<object, Page>? _editor;
    private readonly Func<MainPage> _foodForm;
    private bool _reload;
    private bool _deleting;
    private readonly Entry _query = Field("Search library");
    private readonly Label _status = Text("", true);
    private readonly Button _more;
    private readonly CollectionView _results = new() { SelectionMode = SelectionMode.Single };
    private readonly ObservableCollection<NutritionChoice> _matches = [];
    private CancellationTokenSource? _request;
    private CancellationTokenSource? _debounce;
    private bool _visible;


    /// <summary>
    /// Builds a paginated, searchable browser for a single library.
    /// </summary>
    /// <param name="model">The provider-specific library state.</param>
    /// <param name="editor">Creates consumption editors when the diary is available.</param>
    /// <param name="foodForm">Creates a fresh reusable food form for authorized edits.</param>
    public NutritionLibraryPage(NutritionLibraryViewModel model, Func<object, Page>? editor, Func<MainPage> foodForm)
    {
        _model = model;
        _editor = editor;
        _foodForm = foodForm;
        Title = model.Kind switch
        {
            NutritionLibraryKind.Recipes => "Recipes", NutritionLibraryKind.Servings => "Saved servings",
            _ => "Food Database"
        };
        if (model.Kind == NutritionLibraryKind.Foods)
        {
            var refresh = new ToolbarItem { Text = "Refresh" };
            refresh.Clicked += async (_, _) => await ReloadAsync();
            ToolbarItems.Add(refresh);
        }
        else
        {
            var create = new ToolbarItem { Text = model.Kind == NutritionLibraryKind.Recipes ? "New recipe" : "New serving" };
            create.Clicked += async (_, _) => await OpenManagementAsync(null);
            ToolbarItems.Add(create);
        }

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
        _more.IsVisible = false;
        var layout = new Grid
        {
            Padding = 12, RowSpacing = 4,
            RowDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }
        };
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
        layout.Add(
            new VerticalStackLayout
                { Spacing = 3, Children = { NutritionLayout.Surface(search, padding: 2), _status } }, 0, 0);
        layout.Add(_results, 0, 1);
        layout.Add(_more, 0, 2);
        Content = layout;
    }

    /// <summary>
    /// Resumes the current query, reloading if PC sync removed records while the section was inactive.
    /// </summary>
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _visible = true;
        if (!_model.CurrentAccount)
        {
            _matches.Clear();
            _more.IsVisible = false;
            SetStatus(_status, "Reopen the library for the active account.", NutritionLayout.Warning);
            return;
        }

        if (_reload || _model.LocalFoodsChanged || _model.Query != FoodLibraryRules.NormalizeQuery(_query.Text))
        {
            await ReloadAsync();
        }
        else if (!_model.Loaded)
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

    /// <summary>Keeps the active provider attached until deletion finishes.</summary>
    /// <returns>Whether the page consumes the back action.</returns>
    protected override bool OnBackButtonPressed()
    {
        return _deleting || base.OnBackButtonPressed();
    }

    /// <summary>Restarts the current search after a change or an explicit refresh.</summary>
    /// <returns>The task that loads the first page of refreshed results.</returns>
    private async Task ReloadAsync()
    {
        if (!_visible || _deleting || !_model.CurrentAccount)
        {
            return;
        }

        _reload = false;
        _debounce?.Cancel();
        ResetResults();
        await LoadAsync();
    }

    /// <summary>Invalidates previous requests and rows immediately, before any search delay.</summary>
    private void ResetResults()
    {
        _request?.Cancel();
        _model.Reset(_query.Text ?? "");
        _matches.Clear();
        _more.IsVisible = false;
        SetStatus(_status, "");
    }

    /// <summary>
    /// Fetches and appends one page on demand.
    /// </summary>
    /// <returns>The page load task.</returns>
    private async Task LoadAsync()
    {
        if (!_visible || !_model.CurrentAccount || _request is { IsCancellationRequested: false } ||
            _model.Loaded && !_model.HasMore)
        {
            return;
        }

        using var request = new CancellationTokenSource();
        _request = request;
        _more.IsEnabled = false;
        SetStatus(_status, "Loading…");
        try
        {
            await _model.PrepareBrowserPageAsync(request.Token);
            if (request.IsCancellationRequested || !_visible || !_model.CurrentAccount)
            {
                return;
            }

            if (_model.LocalFoodsChanged)
            {
                await ReloadAsync();
                return;
            }

            AppendPage();
            _more.Text = "Load more";
            _more.IsVisible = _model.HasMore;
            DescribeMatches();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // The browser was closed.
        }
        catch (Exception exception)
        {
            if (_visible && !request.IsCancellationRequested && _model.CurrentAccount)
            {
                if (_model.HasFullBrowserPage)
                {
                    AppendPage();
                }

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

    /// <summary>Displays the next buffered rows once, including a full page available during a failed lookahead.</summary>
    private void AppendPage()
    {
        foreach (var item in _model.TakeBrowserPage())
        {
            _matches.Add(item);
        }
    }

    /// <summary>
    /// Resets changed queries immediately and debounces the first provider read.
    /// </summary>
    /// <returns>The search task.</returns>
    private async Task SearchAsync()
    {
        if (!_visible || _deleting || !_model.CurrentAccount ||
            FoodLibraryRules.NormalizeQuery(_query.Text) == _model.Query)
        {
            return;
        }

        _debounce?.Cancel();
        ResetResults();
        using var request = new CancellationTokenSource();
        _debounce = request;
        try
        {
            await Task.Delay(250, request.Token);
            if (!request.IsCancellationRequested)
            {
                await LoadAsync();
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
        if (_request is { IsCancellationRequested: false } || !_visible || !_model.CurrentAccount)
        {
            return;
        }

        using var request = new CancellationTokenSource();
        _request = request;
        SetStatus(_status, "Loading details…");
        try
        {
            await ShowDetailAsync(choice, request.Token);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // The browser was closed.
        }
        catch (Exception exception)
        {
            if (_visible && !request.IsCancellationRequested && _model.CurrentAccount)
            {
                SetStatus(_status, Error(exception), "ErrorColor");
            }
        }
        finally
        {
            await FinishDetailRequestAsync(request);
        }
    }

    /// <summary>Shows food actions or source details while the requesting account is still visible.</summary>
    /// <param name="choice">The selected library item.</param>
    /// <param name="token">Cancels the detail lookup when leaving the browser.</param>
    /// <returns>The detail lookup and navigation task.</returns>
    private async Task ShowDetailAsync(NutritionChoice choice, CancellationToken token)
    {
        var source = await _model.ReadDetailAsync(choice, token);
        if (!_visible || token.IsCancellationRequested || !_model.CurrentAccount)
        {
            return;
        }

        if (source is null)
        {
            SetStatus(_status, "This item is no longer available.", NutritionLayout.Warning);
            return;
        }

        DescribeMatches();
        if (_model.Kind == NutritionLibraryKind.Foods)
        {
            await ChooseFoodActionAsync(choice, token);
        }
        else
        {
            await ChooseManagementAsync(choice, source, token);
        }
    }

    /// <summary>Releases the current request and applies a deferred reload when visible.</summary>
    /// <param name="request">The completed detail request.</param>
    /// <returns>The deferred reload task, if needed.</returns>
    private async Task FinishDetailRequestAsync(CancellationTokenSource request)
    {
        if (_request != request)
        {
            return;
        }

        _request = null;
        if (_reload && _visible)
        {
            await ReloadAsync();
        }
    }

    /// <summary>Separates consumption from version-checked management on the same food row.</summary>
    /// <param name="choice">The selected local or cloud food.</param>
    /// <param name="token">Cancels work when leaving the browser or superseding the query.</param>
    /// <returns>The selected action and any required navigation.</returns>
    private async Task ChooseFoodActionAsync(NutritionChoice choice, CancellationToken token)
    {
        var options = _editor == null ? new[] { "Edit" } : new[] { "Log food or drink", "Edit" };
        var action = await DisplayActionSheet(choice.Name, "Cancel", "Delete", options);
        token.ThrowIfCancellationRequested();
        if (!_model.CurrentAccount)
        {
            return;
        }

        if (action == "Log food or drink" && _editor != null)
        {
            await HomePage.PushSectionAsync(this, _editor(choice.Source));
            return;
        }

        if (action is not ("Edit" or "Delete"))
        {
            return;
        }

        SetStatus(_status, "Checking saved food…");
        var food = await _model.ResolveFoodAsync(choice, token);
        token.ThrowIfCancellationRequested();
        DescribeMatches();
        if (action == "Edit")
        {
            var form = _foodForm();
            form.EditFood(food);
            _reload = true;
            await HomePage.PushSectionAsync(this, form);
            return;
        }

        if (!await DisplayAlert("Delete food", $"Delete {food.Name}?", "Delete", "Cancel") ||
            token.IsCancellationRequested)
        {
            return;
        }

        _deleting = true;
        NavigationPage.SetHasBackButton(this, false);
        Content!.IsEnabled = false;
        try
        {
            await _model.DeleteAsync(food);
            _reload = true;
        }
        finally
        {
            _deleting = false;
            NavigationPage.SetHasBackButton(this, true);
            Content.IsEnabled = true;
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
        var row = new Grid
        {
            ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 10
        };
        row.Add(icon, 0);
        row.Add(new VerticalStackLayout { Spacing = 2, Children = { title, details } }, 1);
        row.Add(arrow, 2);
        var card = NutritionLayout.Surface(row);
        card.Margin = new Thickness(0, 0, 0, 5);
        return card;
    }
}
