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
    private readonly DateOnly _date;
    private readonly Func<NutritionLibraryKind, NutritionLibraryViewModel>? _library;
    private readonly NutritionLibraryViewModel? _account;
    private readonly VerticalStackLayout _body = new() { Spacing = 6 };
    private readonly Entry _query = Field("Search foods, drinks, servings and recipes");
    private readonly VerticalStackLayout _matches = new() { Spacing = 6 };
    private readonly Label _message = Text("", true);
    private readonly VerticalStackLayout _search = new() { Spacing = 6 };
    private readonly IntakeForm _active;
    private readonly MealDraftViewModel _meal = new();
    private CancellationTokenSource? _request;
    private CancellationTokenSource? _selection;
    private Window? _window;
    private bool _visible;
    private bool Current => _account?.CurrentAccount ?? true;

    /// <summary>Hosts a searchable meal draft or historical edit on the existing editor route.</summary>
    /// <param name="store">The account-scoped diary store.</param>
    /// <param name="date">The immutable intake date.</param>
    /// <param name="entry">An existing snapshot or starting template.</param>
    /// <param name="version">The saved diary version for edits.</param>
    /// <param name="confirmed">Publishes confirmed changes to the shared diary.</param>
    /// <param name="refreshed">Reconciles a refreshed day.</param>
    /// <param name="library">Creates independent search cursors for new registrations.</param>
    /// <param name="source">An initial selection from the existing library browser.</param>
    /// <exception cref="DataStoreException">The initial library selection is unsupported or invalid.</exception>
    public DiaryEditorPage(SupabaseNutritionStore store, DateOnly date, JsonObject entry, string? version,
        Action<DiaryEntry> confirmed, Action<DiaryDay> refreshed,
        Func<NutritionLibraryKind, NutritionLibraryViewModel>? library = null,
        object? source = null)
    {
        _date = date;
        _library = library;
        _account = library?.Invoke(NutritionLibraryKind.Foods);
        Title = version == null ? "Register intake" : "Edit entry";
        _active = new IntakeForm(this, store, date, entry, version, confirmed, refreshed);
        if (library != null)
        {
            BuildSearch();
            if (source != null)
            {
                AddInitialItem(entry, source);
            }
        }

        _body.Children.Add(_active.Layout);
        Content = new ScrollView { Content = _body };
    }

    /// <summary>Seeds a searchable meal from a library shortcut using its original verification cursor.</summary>
    /// <param name="entry">The preloaded diary snapshot.</param>
    /// <param name="source">The selected library record.</param>
    /// <exception cref="DataStoreException">The record is not a supported intake source.</exception>
    private void AddInitialItem(JsonObject entry, object source)
    {
        var (kind, id) = source switch
        {
            NutritionRecipe recipe => (NutritionLibraryKind.Recipes, recipe.Id),
            NutritionServing serving => (NutritionLibraryKind.Servings, serving.Id),
            NutritionFood food => (NutritionLibraryKind.Foods, food.Id),
            _ => throw new DataStoreException("This item is unavailable for registration.")
        };
        SelectEntry(entry, _library!(kind), new NutritionChoice(id, entry["name"]!.ToString(), "", source));
    }

    /// <summary>Builds the shared registration controls without turning query text into a manual entry.</summary>
    private void BuildSearch()
    {
        _query.MaxLength = 200;
        _query.TextChanged += async (_, _) => await SearchAsync();
        _search.Children.Add(NutritionLayout.SearchField(_query));
        _search.Children.Add(_message);
        _search.Children.Add(_matches);
        _search.Children.Add(NutritionLayout.Row(Action("+ One-off food", () => OpenManualAsync(false)),
            Action("+ One-off drink", () => OpenManualAsync(true))));
        _body.Children.Add(new VerticalStackLayout
        {
            Margin = new Thickness(12, 10, 12, 0), Spacing = 6,
            Children = { Text($"Register for {_date:d}", true), _search }
        });
    }

    /// <summary>Opens a temporary portion form while retaining every card and the current search.</summary>
    /// <param name="drink">Whether the user selected a drink.</param>
    /// <returns>The guarded section navigation task.</returns>
    private Task OpenManualAsync(bool drink)
    {
        if (!_visible || !Current || _active.Locked)
        {
            return Task.CompletedTask;
        }

        var page = new ManualMealPage(_date, drink, () => Current && !_active.Locked, _active.AddItem);
        return HomePage.PushSectionAsync(this, page);
    }

    /// <summary>Prevents replacing an unconfirmed registration before reconciliation.</summary>
    private void UpdateSearchLock()
    {
        _search.IsEnabled = !_active.Locked;
        _active.SetMealEnabled(_search.IsEnabled);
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

        if (_active.Finished)
        {
            SetStatus(_message, "This draft is closed. Go back to return to Foods.");
            return;
        }

        if (_library != null && !_active.Locked)
        {
            _ = SearchAsync();
        }
    }

    /// <summary>Guards removal of the editor, including a section reset from a child page.</summary>
    /// <param name="host">The visible page presenting the confirmation.</param>
    /// <param name="navigate">Removes the editor after approval.</param>
    /// <returns>Whether the requested navigation completed.</returns>
    public Task<bool> LeaveAsync(Page host, Func<Task<bool>> navigate)
    {
        return _active.Submitting
            ? Task.FromResult(false)
            : _meal.LeaveAsync(_active.Finished, () => host.DisplayAlert("Unregistered intake",
                "Are you sure you want to leave? You have unregistered intake.", "Leave", "Stay"), navigate);
    }

    /// <summary>Handles toolbar, Android and form cancellation without removing the draft on Stay.</summary>
    /// <returns>Completion of the guarded back request.</returns>
    public async Task RequestBackAsync()
    {
        try
        {
            await LeaveAsync(this, async () =>
            {
                if (!_visible || Navigation.NavigationStack.LastOrDefault() != this)
                {
                    return false;
                }

                return await Navigation.PopAsync() == this;
            });
        }
        catch (Exception exception)
        {
            await DisplayAlert("Unable to go back", Error(exception), "OK");
        }
    }

    /// <summary>Routes device Back through the same confirmation as the toolbar.</summary>
    /// <returns>Whether the page handled Back.</returns>
    protected override bool OnBackButtonPressed()
    {
        _ = RequestBackAsync();
        return true;
    }

    /// <summary>Invalidates queued searches and detail reads while retaining the draft.</summary>
    protected override void OnDisappearing()
    {
        _visible = false;
        _request?.Cancel();
        _active.CancelReview();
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
        if (!_visible || !Current || _active.Locked)
        {
            return;
        }

        var query = _query.Text?.Trim() ?? "";
        if (query.Length < 2)
        {
            SetStatus(_message, query.Length == 0 ? "" : "Enter at least 2 characters to search.");
            return;
        }

        await RunQueryAsync(query);
    }

    /// <summary>Owns the debounce and library reads until the query completes or is superseded.</summary>
    /// <param name="query">The trimmed query with at least two characters.</param>
    /// <returns>The search and inline feedback task.</returns>
    private async Task RunQueryAsync(string query)
    {
        using var request = new CancellationTokenSource();
        _request = request;
        SetStatus(_message, "Searching…");
        try
        {
            await Task.Delay(300, request.Token);
            await SearchLibrariesAsync(query, request.Token);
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
        return !token.IsCancellationRequested && _visible && Current && !_active.Locked;
    }

    /// <summary>Clears only the request which just completed.</summary>
    /// <param name="request">The finishing operation.</param>
    private void EndRequest(CancellationTokenSource request)
    {
        if (_selection == request)
        {
            _selection = null;
        }

        if (_request == request)
        {
            _request = null;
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
            if (!Live(token))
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
            SetStatus(_message,
                warnings.Count > 0 ? string.Join(" ", warnings) :
                _matches.Children.Count == 0 ? "No matching items." : "");
        }
    }

    /// <summary>Skips unavailable servings and source-only matches that Web does not offer for intake.</summary>
    /// <param name="reader">The current library and search cursor.</param>
    /// <param name="token">Cancels superseded queries.</param>
    /// <returns>The next displayable page and continuation cursor.</returns>
    private static async Task<(NutritionChoice[] Items, long? Cursor)> ReadMatchesAsync(
        NutritionLibraryViewModel reader, CancellationToken token)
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
                                                  row.Name.Contains(reader.Query, StringComparison.OrdinalIgnoreCase))
                .ToArray();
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
    private void AppendResults(VerticalStackLayout group, NutritionLibraryViewModel reader, NutritionChoice[] items,
        ref int index)
    {
        var end = Math.Min(index + 5, items.Length);
        while (index < end)
        {
            var item = items[index++];
            var kind = item.Source switch
            {
                NutritionServing => "Serving", NutritionRecipe => "Recipe", NutritionFood { Unit: "ml" } => "Drink",
                _ => "Food"
            };
            group.Children.Insert(group.Children.Count - 1,
                Action($"{kind} · {item.Name}\n{item.Details}", () => SelectAsync(reader, item)));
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
        if (!_visible || !Current || reader.Query != _query.Text?.Trim() || _active.Locked ||
            _selection is { IsCancellationRequested: false })
        {
            return;
        }

        reader = _library!(reader.Kind);
        _request?.Cancel();
        using var request = new CancellationTokenSource();
        _selection = request;
        _request = request;
        SetStatus(_message, "Loading portion…");
        try
        {
            await LoadSelectionAsync(reader, choice, request.Token);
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

    /// <summary>Appends a fully loaded result only while its query and account remain active.</summary>
    /// <param name="reader">The selected library's independent detail reader.</param>
    /// <param name="choice">The requested record.</param>
    /// <param name="token">Cancels superseded selections.</param>
    /// <returns>The detail read and card creation task.</returns>
    /// <exception cref="DataStoreException">The record disappeared or its portion is invalid.</exception>
    /// <exception cref="OperationCanceledException">The selection was superseded during the read.</exception>
    private async Task LoadSelectionAsync(NutritionLibraryViewModel reader, NutritionChoice choice, CancellationToken token)
    {
        var source = await reader.ReadIntakeAsync(choice, token);
        if (!Live(token))
        {
            return;
        }

        if (source == null)
        {
            throw new DataStoreException("This item is no longer available.");
        }

        SelectEntry(DiaryPortions.Create(_date, false, source), reader, choice);
        if (reader.Cached)
        {
            SetStatus(_message, "Using a cached source. Review values before saving.", NutritionLayout.Warning);
        }
    }

    /// <summary>Adds a portion to the draft and clears only the search query.</summary>
    /// <param name="entry">The source snapshot.</param>
    /// <param name="reader">The library to recheck before saving.</param>
    /// <param name="choice">The selected record's identity.</param>
    /// <exception cref="DataStoreException">The selected portion has no valid ingredient.</exception>
    private void SelectEntry(JsonObject entry, NutritionLibraryViewModel reader, NutritionChoice choice)
    {
        var item = new MealItemViewModel(entry, async token =>
        {
            var source = await reader.ReadIntakeAsync(choice, token);
            return (source, reader.Cached);
        });
        _active.AddItem(item);
        _query.Unfocus();
        _query.Text = "";
    }

    /// <summary>Rechecks new library selections without ever recalculating a historical diary edit.</summary>
    /// <returns>Whether the reviewed snapshot may be submitted.</returns>
    /// <exception cref="DataStoreException">A selected library record changed or is unavailable.</exception>
    private async Task<bool> VerifySelectionAsync()
    {
        _request?.Cancel();
        if (!Current || !_visible)
        {
            return false;
        }

        using var request = new CancellationTokenSource();
        _request = request;
        try
        {
            var cached = await _meal.VerifyAsync(_date, request.Token);
            if (cached && Current && _visible && !await DisplayAlert("Cached portions",
                    "Some items could only be checked against cached data. Save the reviewed meal?", "Save", "Cancel"))
            {
                return false;
            }

            return !request.IsCancellationRequested && Current && _visible;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            return false;
        }
        finally
        {
            EndRequest(request);
        }
    }
}
