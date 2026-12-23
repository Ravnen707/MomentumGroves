using System.Text.Json.Nodes;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.Service.Supabase;
using MomentumGroves.Mobile.ViewModels;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

partial class DiaryEditorPage
{
    private const string Library = "Search";
    private const string External = "Frida and Open Food Facts";
    private readonly CheckBox _external = new();
    private const string ManualFood = "Manual food";
    private const string ManualDrink = "Manual drink";
    private readonly SupabaseNutritionStore _store;
    private readonly DateOnly _date;
    private readonly Action<DiaryEntry> _confirmed;
    private readonly Action<DiaryDay> _refreshed;
    private readonly Func<NutritionLibraryKind, NutritionLibraryViewModel>? _library;
    private readonly NutritionLibraryViewModel? _account;
    private readonly SyncService? _pc;
    private readonly VerticalStackLayout _body = new() { Spacing = 6 };
    private readonly ContentView _slot = new();
    private readonly Picker _mode = new() { Title = "Intake source", ItemsSource = new[] { Library, ManualFood, ManualDrink } };
    private readonly Entry _query = Field("Search foods, drinks, servings and recipes");
    private readonly VerticalStackLayout _matches = new() { Spacing = 6 };
    private readonly Label _message = Text("", true);
    private readonly VerticalStackLayout _search = new() { Spacing = 6 };
    private readonly Dictionary<string, IntakeForm> _manual = [];
    private IntakeForm? _active;
    private IntakeForm? _selected;
    private IntakeForm? _externalDraft;
    private NutritionLibraryViewModel? _reader;
    private NutritionChoice? _choice;
    private JsonObject? _snapshot;
    private CancellationTokenSource? _request;
    private Window? _window;
    private bool _visible;
    private string Mode => _mode.SelectedItem is string selected && selected != Library
        ? selected : _external.IsChecked ? External : Library;
    private bool Current => _account?.CurrentAccount ?? true;

    /// <summary>Hosts independent manual drafts and one selected library portion on the existing editor route.</summary>
    /// <param name="store">The account-scoped diary store.</param>
    /// <param name="date">The immutable intake date.</param>
    /// <param name="entry">An existing snapshot or starting template.</param>
    /// <param name="version">The saved diary version for edits.</param>
    /// <param name="confirmed">Publishes confirmed changes to the shared diary.</param>
    /// <param name="refreshed">Reconciles a refreshed day.</param>
    /// <param name="library">Creates independent search cursors for new registrations.</param>
    /// <param name="pc">Optional authenticated catalogue access.</param>
    /// <param name="source">An initial selection from the existing library browser.</param>
    public DiaryEditorPage(SupabaseNutritionStore store, DateOnly date, JsonObject entry, string? version,
        Action<DiaryEntry> confirmed, Action<DiaryDay> refreshed, Func<NutritionLibraryKind, NutritionLibraryViewModel>? library = null,
        SyncService? pc = null, object? source = null)
    {
        _store = store;
        _date = date;
        _confirmed = confirmed;
        _refreshed = refreshed;
        _library = library;
        _pc = pc;
        _account = library?.Invoke(NutritionLibraryKind.Foods);
        Title = version == null ? "Register intake" : "Edit entry";
        if (library == null)
        {
            ShowForm(new IntakeForm(this, store, date, entry, version, confirmed, refreshed));
        }
        else
        {
            BuildSearch();
            if (source != null)
            {
                var (kind, id) = source switch
                {
                    NutritionRecipe recipe => (NutritionLibraryKind.Recipes, recipe.Id),
                    NutritionServing serving => (NutritionLibraryKind.Servings, serving.Id),
                    NutritionFood food => (NutritionLibraryKind.Foods, food.Id),
                    _ => throw new DataStoreException("This item is unavailable for registration.")
                };
                SelectEntry(entry, library(kind), new NutritionChoice(id, entry["name"]!.ToString(), "", source));
            }
        }
        _body.Children.Add(_slot);
        Content = new ScrollView { Content = _body };
    }

    /// <summary>Builds the shared registration controls without turning query text into a manual entry.</summary>
    private void BuildSearch()
    {
        _mode.SelectedIndex = 0;
        _mode.SelectedIndexChanged += (_, _) => SwitchMode();
        _query.MaxLength = 200;
        _query.TextChanged += async (_, _) => await SearchAsync();
        const string caption = "Search external catalogues";
        SemanticProperties.SetDescription(_external, caption);
        _external.CheckedChanged += (_, _) => SwitchMode();
        _search.Children.Add(new HorizontalStackLayout
        {
            Spacing = 6, Children = { _external, Text(caption) }
        });
        _search.Children.Add(_query);
        _search.Children.Add(_message);
        _search.Children.Add(_matches);
        _body.Children.Add(new VerticalStackLayout
        {
            Margin = new Thickness(12, 10, 12, 0), Spacing = 6,
            Children = { Text($"Register for {_date:d}", true), _mode, _search }
        });
    }

    /// <summary>Displays only the active draft while retaining the other modes' input controls.</summary>
    /// <param name="form">The reviewed draft, or null until selection.</param>
    private void ShowForm(IntakeForm? form)
    {
        _active = form;
        _slot.IsVisible = true;
        _slot.Content = form?.Layout;
        UpdateModeLock();
    }

    /// <summary>Prevents replacing an unconfirmed registration before reconciliation.</summary>
    private void UpdateModeLock()
    {
        _mode.IsEnabled = _search.IsEnabled = _active?.Locked != true;
    }

    /// <summary>Changes input modes without forwarding a library query to an external catalogue.</summary>
    private void SwitchMode()
    {
        _request?.Cancel();
        _matches.Children.Clear();
        _search.IsVisible = Mode is not (ManualFood or ManualDrink);
        if (!_search.IsVisible)
        {
            if (!_manual.TryGetValue(Mode, out var form))
            {
                form = NewForm(DiaryPortions.Create(_date, Mode == ManualDrink, null));
                _manual.Add(Mode, form);
            }
            ShowForm(form);
            return;
        }
        ShowForm(Mode == Library ? _selected : _externalDraft);
        _query.Placeholder = Mode == Library ? "Search foods, drinks, servings and recipes" : $"Search {Mode}";
        if (string.IsNullOrEmpty(_query.Text))
        {
            _ = SearchAsync();
        }
        else
        {
            _query.Text = "";
        }
    }

    /// <summary>Creates a draft retaining the editor's original diary date.</summary>
    /// <param name="entry">The selected snapshot or explicit manual template.</param>
    /// <returns>The editable portion.</returns>
    private IntakeForm NewForm(JsonObject entry)
    {
        return new IntakeForm(this, _store, _date, entry, null, _confirmed, _refreshed);
    }

    /// <summary>Restarts an outstanding search when this section becomes visible.</summary>
    protected override void OnAppearing()
    {
        base.OnAppearing();
        _visible = true;
        _window = Window;
        if (_window != null)
        {
            _window.Resumed += ResumeSearch;
        }
        ResumeSearch(this, EventArgs.Empty);
    }

    /// <summary>Refreshes results for the current account without changing an existing portion.</summary>
    /// <param name="sender">The returning window or editor.</param>
    /// <param name="args">The lifecycle event.</param>
    private void ResumeSearch(object? sender, EventArgs args)
    {
        if (!Current)
        {
            _request?.Cancel();
            _body.Children.Clear();
            _body.Children.Add(Text("Reopen Register intake for the active account."));
            return;
        }
        if (_active?.Finished == true)
        {
            SetStatus(_message, "This draft is closed. Go back to return to Foods.");
            return;
        }
        if (_library != null && _active?.Locked != true)
        {
            _ = SearchAsync();
        }
    }

    /// <summary>Protects the editor while a write awaits acknowledgement.</summary>
    /// <returns>Whether the page handled Back.</returns>
    protected override bool OnBackButtonPressed()
    {
        return _active?.Submitting == true || base.OnBackButtonPressed();
    }

    /// <summary>Invalidates queued searches and detail reads while retaining the draft.</summary>
    protected override void OnDisappearing()
    {
        _visible = false;
        _request?.Cancel();
        _active?.CancelReview();
        if (_window != null)
        {
            _window.Resumed -= ResumeSearch;
        }
        base.OnDisappearing();
    }

    /// <summary>Debounces input and invalidates earlier requests before clearing their results.</summary>
    /// <returns>The current query task.</returns>
    private async Task SearchAsync()
    {
        _request?.Cancel();
        _matches.Children.Clear();
        if (!_visible || !Current || !_search.IsVisible || _active?.Locked == true)
        {
            return;
        }
        var query = _query.Text?.Trim() ?? "";
        _slot.IsVisible = query.Length == 0;
        if (query.Length == 0)
        {
            SetStatus(_message, _active != null ? "Search again to change the selected item." : "Search by name or choose manual entry.");
            return;
        }
        if (Mode != Library && query.Length is < 2 or > 80)
        {
            SetStatus(_message, "Enter 2–80 characters for catalogue search.");
            return;
        }
        using var request = new CancellationTokenSource();
        _request = request;
        SetStatus(_message, "Searching…");
        try
        {
            await Task.Delay(300, request.Token);
            if (Mode == Library)
            {
                await SearchLibrariesAsync(query, request.Token);
            }
            else
            {
                await SearchCatalogueAsync(query, request.Token);
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // Superseded input or a different section now owns the screen.
        }
        catch (Exception error)
        {
            if (Live(request.Token))
            {
                SetStatus(_message, Error(error), "ErrorColor");
            }
        }
        finally
        {
            EndRequest(request);
        }
    }

    /// <summary>Checks visibility, request ownership and account revision after an asynchronous read.</summary>
    /// <param name="token">The operation token.</param>
    /// <returns>Whether results may still be applied.</returns>
    private bool Live(CancellationToken token)
    {
        return !token.IsCancellationRequested && _visible && Current && _active?.Locked != true;
    }

    /// <summary>Clears only the request which just completed.</summary>
    /// <param name="request">The finishing operation.</param>
    private void EndRequest(CancellationTokenSource request)
    {
        if (_request == request)
        {
            _request = null;
        }
    }

    /// <summary>Searches both external providers and retains results if one is unavailable.</summary>
    /// <param name="query">The trimmed catalogue search.</param>
    /// <param name="token">Cancels obsolete searches.</param>
    /// <returns>The catalogue rendering task.</returns>
    private async Task SearchCatalogueAsync(string query, CancellationToken token)
    {
        var warnings = new List<string>();
        foreach (var drinks in new[] { false, true })
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var products = await _pc!.SearchCatalogueAsync(query, drinks, token);
                if (!Live(token))
                {
                    return;
                }
                ShowCatalogue(products, drinks);
            }
            catch (Exception error) when (!token.IsCancellationRequested)
            {
                warnings.Add($"{(drinks ? "Open Food Facts" : "Frida")}: {Error(error)}");
            }
        }
        if (Live(token))
        {
            SetStatus(_message, warnings.Count > 0 ? string.Join("\n", warnings) :
                _matches.Children.Count == 0 ? "No matching items." : "");
        }
    }

    /// <summary>Offers labelled catalogue snapshots for explicit review.</summary>
    /// <param name="products">The matching products.</param>
    /// <param name="drink">Whether the source provides values per 100 ml.</param>
    private void ShowCatalogue(IEnumerable<CatalogueProduct> products, bool drink)
    {
        var mode = Mode;
        var query = _query.Text;
        foreach (var product in products)
        {
            var label = $"{(drink ? "Drink" : "Food")} · {product.Name}\n{product.Source} · per 100 {(drink ? "ml" : "g")}";
            _matches.Children.Add(Action(label, () =>
            {
                if (_visible && Current && mode == Mode && query == _query.Text && _active?.Locked != true)
                {
                    try
                    {
                        var entry = DiaryPortions.CreateCatalogue(_date, product.Name, product.Source, drink,
                            new(product.Kcal, product.Protein, product.Carbs, product.Fat, product.Fiber));
                        SelectEntry(entry, null, null);
                    }
                    catch (DataStoreException)
                    {
                        SetStatus(_message, "Incomplete catalogue nutrition. Use manual entry to supply missing values.", NutritionLayout.Warning);
                    }
                }
                return Task.CompletedTask;
            }));
        }
    }

    /// <summary>Searches authorized libraries in sequence through the shared session gate.</summary>
    /// <param name="query">The trimmed query.</param>
    /// <param name="token">Cancels superseded queries.</param>
    /// <returns>The combined result rendering task.</returns>
    private async Task SearchLibrariesAsync(string query, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Live(token))
        {
            return;
        }
        var warnings = new List<string>();
        foreach (var kind in Enum.GetValues<NutritionLibraryKind>())
        {
            if (!Live(token) || query.Length < 2 && kind != NutritionLibraryKind.Recipes)
            {
                continue;
            }
            var reader = _library!(kind);
            reader.Reset(query);
            try
            {
                var page = await ReadMatchesAsync(reader, token);
                if (Live(token) && page.Items.Length > 0)
                {
                    RenderPage(reader, page.Items, page.Cursor);
                }
                if (reader.Cached)
                {
                    warnings.Add($"{kind} cached.");
                }
            }
            catch (Exception error) when (!token.IsCancellationRequested)
            {
                warnings.Add($"{kind}: {Error(error)}");
            }
        }
        if (Live(token))
        {
            var empty = query.Length < 2 ? "Enter at least 2 characters for foods and servings." : "No matching items.";
            SetStatus(_message, warnings.Count > 0 ? string.Join(" ", warnings) : _matches.Children.Count == 0 ? empty : "");
        }
    }

    /// <summary>Skips unavailable servings and source-only matches that Web does not offer for intake.</summary>
    /// <param name="reader">The current library and search cursor.</param>
    /// <param name="token">Cancels superseded queries.</param>
    /// <returns>The next displayable page and continuation cursor.</returns>
    private static async Task<(NutritionChoice[] Items, long? Cursor)> ReadMatchesAsync(NutritionLibraryViewModel reader, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var page = await reader.ReadAsync(token);
            token.ThrowIfCancellationRequested();
            if (reader.Kind != NutritionLibraryKind.Servings || !reader.CurrentAccount)
            {
                return page;
            }
            var matches = page.Items.Where(row => row.Source is NutritionServing { SourceName: not null } &&
                row.Name.Contains(reader.Query, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length > 0 || page.Cursor == null || page.Cursor == reader.NextCursor)
            {
                return (matches, page.Cursor);
            }
            reader.Apply(page.Cursor);
        }
    }

    /// <summary>Renders a compact set of rows per source with access to the rest of each cursor.</summary>
    /// <param name="reader">The originating library cursor.</param>
    /// <param name="items">The current page.</param>
    /// <param name="cursor">The next server cursor.</param>
    private void RenderPage(NutritionLibraryViewModel reader, NutritionChoice[] items, long? cursor)
    {
        reader.Apply(cursor);
        var group = new VerticalStackLayout { Spacing = 5 };
        _matches.Children.Add(group);
        var index = 0;
        var more = Action($"More {reader.Kind.ToString().ToLowerInvariant()}", async () =>
        {
            if (index < items.Length)
            {
                AppendResults(group, reader, items, ref index);
                return;
            }
            await LoadMoreAsync(group, reader);
        });
        group.Children.Add(more);
        AppendResults(group, reader, items, ref index);
    }

    /// <summary>Adds up to five matching items before the group's continuation button.</summary>
    /// <param name="group">The current source group.</param>
    /// <param name="reader">The source library.</param>
    /// <param name="items">The current page.</param>
    /// <param name="index">Next row to display.</param>
    private void AppendResults(VerticalStackLayout group, NutritionLibraryViewModel reader, NutritionChoice[] items, ref int index)
    {
        var end = Math.Min(index + 5, items.Length);
        while (index < end)
        {
            var item = items[index++];
            var kind = item.Source switch
            {
                NutritionServing => "Serving", NutritionRecipe => "Recipe", NutritionFood { Unit: "ml" } => "Drink", _ => "Food"
            };
            group.Children.Insert(group.Children.Count - 1, Action($"{kind} · {item.Name}\n{item.Details}", () => SelectAsync(reader, item)));
        }
        ((Button)group.Children[^1]).IsVisible = index < items.Length || reader.NextCursor != null;
    }

    /// <summary>Loads another page without sharing the cursor with a different library.</summary>
    /// <param name="group">The source group requesting more results.</param>
    /// <param name="reader">Its independent cursor.</param>
    /// <returns>The next page task.</returns>
    private async Task LoadMoreAsync(VerticalStackLayout group, NutritionLibraryViewModel reader)
    {
        if (_request != null || !Current || !reader.CurrentAccount || !_matches.Children.Contains(group) || !_visible)
        {
            return;
        }
        using var request = new CancellationTokenSource();
        _request = request;
        group.IsEnabled = false;
        try
        {
            var page = await ReadMatchesAsync(reader, request.Token);
            if (Live(request.Token))
            {
                ((Button)group.Children[^1]).IsVisible = false;
                RenderPage(reader, page.Items, page.Cursor);
                if (reader.Cached)
                {
                    SetStatus(_message, "Showing cached results.", NutritionLayout.Warning);
                }
            }
        }
        catch (Exception error)
        {
            if (Live(request.Token))
            {
                SetStatus(_message, Error(error), "ErrorColor");
            }
        }
        finally
        {
            group.IsEnabled = true;
            EndRequest(request);
        }
    }

    /// <summary>Loads the complete selected record without registering it.</summary>
    /// <param name="reader">The library owning this result.</param>
    /// <param name="choice">The selected typed result.</param>
    /// <returns>The detail read task.</returns>
    private async Task SelectAsync(NutritionLibraryViewModel reader, NutritionChoice choice)
    {
        if (!_visible || !Current || Mode != Library || reader.Query != _query.Text?.Trim() || _active?.Locked == true)
        {
            return;
        }
        reader = _library!(reader.Kind);
        _request?.Cancel();
        using var request = new CancellationTokenSource();
        _request = request;
        SetStatus(_message, "Loading portion…");
        try
        {
            var source = await reader.ReadIntakeAsync(choice, request.Token);
            if (!Live(request.Token))
            {
                return;
            }
            if (source == null)
            {
                throw new DataStoreException("This item is no longer available.");
            }
            var entry = DiaryPortions.Create(_date, false, source);
            SelectEntry(entry, reader, choice);
            if (reader.Cached)
            {
                SetStatus(_message, "Using a cached source. Review values before saving.", NutritionLayout.Warning);
            }
        }
        catch (Exception error)
        {
            if (Live(request.Token))
            {
                SetStatus(_message, Error(error), "ErrorColor");
            }
        }
        finally
        {
            EndRequest(request);
        }
    }

    /// <summary>Replaces the selected portion while keeping independent manual drafts.</summary>
    /// <param name="entry">The source snapshot.</param>
    /// <param name="reader">The library to recheck before saving.</param>
    /// <param name="choice">The selected record's identity.</param>
    private void SelectEntry(JsonObject entry, NutritionLibraryViewModel? reader, NutritionChoice? choice)
    {
        var form = NewForm(entry);
        if (Mode == External)
        {
            _externalDraft = form;
        }
        else
        {
            _selected = form;
            _reader = reader;
            _choice = choice;
            _snapshot = entry;
        }
        ShowForm(form);
        _query.Unfocus();
        _query.Text = "";
    }

    /// <summary>Rechecks new library selections without ever recalculating a historical diary edit.</summary>
    /// <returns>Whether the reviewed snapshot may be submitted.</returns>
    private async Task<bool> VerifySelectionAsync()
    {
        _request?.Cancel();
        if (_active != _selected || _reader == null || _choice == null || _snapshot == null)
        {
            return Current && _visible;
        }
        using var request = new CancellationTokenSource();
        _request = request;
        object? source;
        try
        {
            source = await _reader.ReadIntakeAsync(_choice, request.Token);
            if (request.IsCancellationRequested)
            {
                return false;
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            return false;
        }
        finally
        {
            EndRequest(request);
        }
        if (source == null || !Current || !_visible)
        {
            throw new DataStoreException("The selected source is no longer available.");
        }
        var latest = DiaryPortions.Create(_date, false, source);
        latest["id"] = _snapshot["id"]?.DeepClone();
        if (!JsonNode.DeepEquals(latest, _snapshot))
        {
            throw new DataStoreException("The selected source changed. Search again to review the latest values.");
        }
        if (_reader.Cached)
        {
            var accepted = await DisplayAlert("Cached portion", "The current source could not be verified. Register the reviewed snapshot?", "Register", "Cancel");
            return accepted && Current && _visible;
        }
        return true;
    }
}
