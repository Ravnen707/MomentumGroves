using System.Collections.ObjectModel;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Data;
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
    private readonly CollectionView _results = new() { SelectionMode = SelectionMode.None };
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
    /// <param name="create">Opens a new record in this library.</param>
    /// <param name="scan">Opens barcode lookup for a new food.</param>
    public NutritionLibraryPage(NutritionLibraryViewModel model, Func<object, Page>? editor, Func<MainPage> foodForm,
        Func<Task> create, Func<Task> scan)
    {
        _model = model;
        _editor = editor;
        _foodForm = foodForm;
        Title = $"My {model.Kind}";
        var refresh = new ToolbarItem { Text = "Refresh" };
        refresh.Clicked += async (_, _) => await ReloadAsync();
        ToolbarItems.Add(refresh);
        _results.ItemsSource = _matches;
        _results.ItemTemplate = new DataTemplate(CreateRow);
        _more = Action("Load more", LoadAsync);
        _more.IsVisible = false;
        var layout = new Grid
        {
            Padding = 12, RowSpacing = 10,
            RowDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }
        };
        layout.Add(BuildHeader(create, scan), 0, 0);
        layout.Add(_results, 0, 1);
        layout.Add(_more, 0, 2);
        Content = layout;
    }

    /// <summary>Groups creation and search above the virtualized matches.</summary>
    /// <param name="create">Creates an item in the active library.</param>
    /// <param name="scan">Starts food barcode lookup.</param>
    /// <returns>The persistent library header.</returns>
    private View BuildHeader(Func<Task> create, Func<Task> scan)
    {
        var subject = _model.Kind switch
        {
            NutritionLibraryKind.Recipes => "recipes",
            NutritionLibraryKind.Servings => "servings",
            _ => "foods and drinks"
        };
        _query.MaxLength = 200;
        _query.Placeholder = $"Search {subject}";
        SemanticProperties.SetDescription(_query, _query.Placeholder);
        _query.TextChanged += async (_, _) => await SearchAsync();
        _status.IsVisible = false;
        _status.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(Label.Text))
            {
                _status.IsVisible = !string.IsNullOrEmpty(_status.Text);
            }
        };
        var actions = CreationActions(_model.Kind, () => BeginCreationAsync(create), () => BeginCreationAsync(scan));
        return new VerticalStackLayout
        {
            Spacing = 10, Children = { Text($"Manage your saved {subject}.", true), actions,
                NutritionLayout.SearchField(_query), _status }
        };
    }

    /// <summary>Clears any filter hiding a newly saved product before returning to My Foods.</summary>
    public void FoodCreated()
    {
        _query.Text = "";
        _reload = true;
    }

    /// <summary>Refreshes the current query after the creation form closes.</summary>
    /// <param name="open">Opens a new record or barcode scanner.</param>
    /// <returns>The navigation task.</returns>
    private Task BeginCreationAsync(Func<Task> open)
    {
        if (!_visible || !_model.CurrentAccount || _deleting)
        {
            return Task.CompletedTask;
        }

        _request?.Cancel();
        _debounce?.Cancel();
        _reload = true;
        return open();
    }

    /// <summary>Builds matching creation shortcuts for the Foods menu and library browser.</summary>
    /// <param name="kind">The destination library.</param>
    /// <param name="create">Creates an item of the requested kind.</param>
    /// <param name="scan">Starts barcode lookup for foods only.</param>
    /// <returns>The library's creation controls.</returns>
    public static View CreationActions(NutritionLibraryKind kind, Func<Task> create, Func<Task> scan)
    {
        if (kind == NutritionLibraryKind.Foods)
        {
            return NutritionLayout.Row(Tile("Scan barcode", NutritionSymbol.Barcode, scan, compact: true),
                Tile("Create food", NutritionSymbol.Plus, create, compact: true));
        }

        var label = kind == NutritionLibraryKind.Recipes ? "Create recipe" : "Create serving";
        return IconButton(Action(label, create, true), NutritionSymbol.Plus);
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

    /// <summary>Appends buffered results and positions a fresh food list at its newest match.</summary>
    private void AppendPage()
    {
        var firstPage = _matches.Count == 0;
        foreach (var item in _model.TakeBrowserPage())
        {
            _matches.Add(item);
        }

        if (firstPage && _matches.Count > 0 && _model.Kind == NutritionLibraryKind.Foods)
        {
            _results.ScrollTo(0, position: ScrollToPosition.Start, animate: false);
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
    /// <param name="action">The card action requested by the user.</param>
    /// <returns>The detail request and navigation task.</returns>
    private async Task OpenDetailAsync(NutritionChoice choice, string action)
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
            await ShowDetailAsync(choice, action, request.Token);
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
    /// <param name="action">The requested card action.</param>
    /// <param name="token">Cancels the detail lookup when leaving the browser.</param>
    /// <returns>The detail lookup and navigation task.</returns>
    private async Task ShowDetailAsync(NutritionChoice choice, string action, CancellationToken token)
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
        if (action == "Log" && _editor != null)
        {
            Page page = source is NutritionFood ? _editor(source) : new NutritionSourcePage(source, _editor);
            await HomePage.PushSectionAsync(this, page);
            return;
        }

        if (_model.Kind == NutritionLibraryKind.Foods)
        {
            await ManageFoodAsync(choice, action, token);
            return;
        }

        await ManageDefinitionAsync(choice.Name, source, action, token);
    }

    /// <summary>Routes changes to a current recipe or serving after the detail lookup.</summary>
    /// <param name="name">The name shown for deletion confirmation.</param>
    /// <param name="source">The full provider snapshot.</param>
    /// <param name="action">The requested management action.</param>
    /// <param name="token">Cancels stale confirmations and edits.</param>
    /// <returns>The management interaction task.</returns>
    /// <exception cref="DataStoreException">The detail is only available offline.</exception>
    private async Task ManageDefinitionAsync(string name, object source, string action, CancellationToken token)
    {
        if (_model.Cached)
        {
            throw new DataStoreException("Reconnect and refresh before changing a cached item.");
        }

        if (action == "Delete")
        {
            await ConfirmDeleteAsync(name, () => _model.ManageAsync(Guid.NewGuid(), source, null), token);
            return;
        }

        await OpenManagementAsync(source, action == "Clone", token);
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

    /// <summary>Resolves the latest authorized food before editing or deleting.</summary>
    /// <param name="choice">The selected row.</param>
    /// <param name="action">Edit or delete.</param>
    /// <param name="token">Cancels obsolete requests.</param>
    /// <returns>The requested management operation.</returns>
    /// <exception cref="DataStoreException">The selected food has changed or is unavailable.</exception>
    private async Task ManageFoodAsync(NutritionChoice choice, string action, CancellationToken token)
    {
        var food = await _model.ResolveFoodAsync(choice, token);
        token.ThrowIfCancellationRequested();
        if (action == "Delete")
        {
            await ConfirmDeleteAsync(food.Name, () => _model.DeleteAsync(food), token);
            return;
        }

        var form = _foodForm();
        form.EditFood(food);
        _reload = true;
        await HomePage.PushSectionAsync(this, form);
    }

    /// <summary>Requires confirmation and holds the browser open during the provider write.</summary>
    /// <param name="name">Name of the record to delete.</param>
    /// <param name="delete">Deletes the original version from its owning provider.</param>
    /// <param name="token">Cancels stale confirmations.</param>
    /// <returns>The confirmed deletion and refresh request.</returns>
    private async Task ConfirmDeleteAsync(string name, Func<Task> delete, CancellationToken token)
    {
        if (!await DisplayAlert("Delete", $"Delete {name}? Past entries stay unchanged. Linked servings may need a new source.",
                "Delete", "Cancel") || token.IsCancellationRequested || !_model.CurrentAccount)
        {
            return;
        }

        _deleting = true;
        NavigationPage.SetHasBackButton(this, false);
        Content!.IsEnabled = false;
        try
        {
            await delete();
            _reload = true;
        }
        finally
        {
            _deleting = false;
            NavigationPage.SetHasBackButton(this, true);
            Content.IsEnabled = true;
        }
    }

    /// <summary>Creates a recyclable card with actions bound to the current record.</summary>
    /// <returns>The library card used by the virtualized collection.</returns>
    private View CreateRow()
    {
        var title = NutritionLayout.Heading("");
        var detail = Text("", true);
        var summary = new MealSummary(new VerticalStackLayout { Spacing = 4, Children = { title, detail } });
        var body = new VerticalStackLayout { Spacing = 10 };
        var card = NutritionLayout.Surface(body, padding: 12);
        card.Margin = new Thickness(0, 0, 0, 10);
        body.Children.Add(summary);
        body.Children.Add(RowActions(card));
        card.BindingContextChanged += (_, _) =>
        {
            if (card.BindingContext is NutritionChoice choice)
            {
                title.Text = choice.Name;
                var (caption, values) = NutritionLibraryViewModel.DescribeSource(choice.Source);
                detail.Text = caption;
                summary.Show(values);
            }
        };
        return card;
    }

    /// <summary>Exposes explicit item actions while retaining diary access for authorized users.</summary>
    /// <param name="card">The container whose binding changes during scrolling.</param>
    /// <returns>The permitted library actions.</returns>
    private Grid RowActions(Border card)
    {
        var actions = new List<View>();
        if (_editor != null)
        {
            actions.Add(Action("Log", () => InvokeRowAsync(card, "Log")));
        }

        actions.Add(Action("Edit", () => InvokeRowAsync(card, "Edit")));
        if (_model.Kind == NutritionLibraryKind.Recipes)
        {
            actions.Add(Action("Clone", () => InvokeRowAsync(card, "Clone")));
        }

        actions.Add(Action("Delete", () => InvokeRowAsync(card, "Delete"), destructive: true));
        return NutritionLayout.Row(actions.ToArray());
    }

    /// <summary>Ignores taps on a recycled card whose record left the current search.</summary>
    /// <param name="card">The tapped library card.</param>
    /// <param name="action">The requested action.</param>
    /// <returns>The detail and navigation task for a current row.</returns>
    private Task InvokeRowAsync(Border card, string action)
    {
        return card.BindingContext is NutritionChoice choice && _matches.Contains(choice)
            ? OpenDetailAsync(choice, action)
            : Task.CompletedTask;
    }
}
