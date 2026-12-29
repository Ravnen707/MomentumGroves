using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.ViewModels;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

partial class NutritionLibraryPage
{
    private partial class DefinitionPage
    {
        private readonly Entry _query = Field("Search");
        private readonly VerticalStackLayout _results = new() { Spacing = 6 };
        private CancellationTokenSource? _search;
        private bool _selecting;

        /// <summary>Offers inline search and an unfiltered browse action on both definition forms.</summary>
        private void AddSourceSearch()
        {
            _query.MaxLength = 200;
            _query.Placeholder = Recipe ? "Search foods and drinks" : "Search sources";
            SemanticProperties.SetDescription(_query, _query.Placeholder);
            _query.TextChanged += async (_, _) => await SearchAsync(false);
            _fields.Children.Add(NutritionLayout.Section(Recipe ? "Add ingredients" : "Choose source",
                NutritionLayout.SearchField(_query), Action("Browse all", () => SearchAsync(true)), _results));
        }

        /// <summary>Prevents detached results from changing a draft.</summary>
        protected override void OnDisappearing()
        {
            ClearResults();
            base.OnDisappearing();
        }

        /// <summary>Invalidates all source cursors and any pending selection.</summary>
        private void ClearResults()
        {
            _search?.Cancel();
            _search?.Dispose();
            _search = null;
            _results.Children.Clear();
            _selecting = false;
        }

        /// <summary>Debounces input and creates a separate cursor for each allowed source type.</summary>
        /// <param name="browse">Whether to include the full library.</param>
        /// <returns>The initial result loading task.</returns>
        private async Task SearchAsync(bool browse)
        {
            ClearResults();
            if (browse)
            {
                _query.Text = "";
            }
            else if (string.IsNullOrWhiteSpace(_query.Text))
            {
                return;
            }

            _search = new CancellationTokenSource();
            var token = _search.Token;
            try
            {
                await Task.Delay(browse ? 0 : 250, token);
                await LoadLibrariesAsync(token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // The replacement search owns the result list.
            }
            catch (Exception error)
            {
                _results.Children.Add(Text(Error(error)));
            }
        }

        /// <summary>Loads permitted sources in order through the provider's shared session.</summary>
        /// <param name="token">The active search lifetime.</param>
        /// <returns>Completion of the initial page for each source type.</returns>
        /// <exception cref="OperationCanceledException">The search has been superseded.</exception>
        private async Task LoadLibrariesAsync(CancellationToken token)
        {
            foreach (var kind in _model.SourceKinds(_original))
            {
                token.ThrowIfCancellationRequested();
                if (!_model.CurrentAccount)
                {
                    return;
                }

                var browser = _model.Sources(kind, _query.Text ?? "");
                var group = new VerticalStackLayout { Spacing = 6 };
                _results.Children.Add(group);
                await LoadSourcesAsync(group, browser, token);
            }
        }

        /// <summary>Appends one result page and keeps a retry action on a failed read.</summary>
        /// <param name="group">The list for this source type.</param>
        /// <param name="browser">The independent paged cursor.</param>
        /// <param name="token">Cancels obsolete searches.</param>
        /// <returns>The page load task.</returns>
        private async Task LoadSourcesAsync(VerticalStackLayout group, NutritionLibraryViewModel browser, CancellationToken token)
        {
            group.IsEnabled = false;
            var footer = new VerticalStackLayout();
            try
            {
                await browser.PrepareBrowserPageAsync(token);
                CheckSource(browser, token);
                AppendSources(group, browser, token);
                footer.IsVisible = browser.HasMore;
            }
            catch (Exception error)
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                footer.Children.Add(Text(Error(error)));
            }

            var label = footer.Children.Count == 0 ? "Load more" : "Retry";
            footer.Children.Add(Action(label, () =>
            {
                group.Children.Remove(footer);
                return LoadSourcesAsync(group, browser, token);
            }));
            group.Children.Add(footer);
            group.IsEnabled = true;
        }

        /// <summary>Renders the next page without disturbing earlier matches.</summary>
        /// <param name="group">The matching library section.</param>
        /// <param name="browser">The cursor that owns these records.</param>
        /// <param name="token">The active search lifetime.</param>
        private void AppendSources(VerticalStackLayout group, NutritionLibraryViewModel browser, CancellationToken token)
        {
            foreach (var choice in browser.TakeBrowserPage())
            {
                var caption = NutritionLibraryViewModel.DescribeSource(choice.Source).Caption;
                group.Children.Add(Action($"{choice.Name} · {caption}", () => ChooseAsync(browser, choice, token)));
            }

            if (group.Children.Count == 0)
            {
                group.Children.Add(Text($"No matching {browser.Kind.ToString().ToLowerInvariant()}.", true));
            }
        }

        /// <summary>Rejects obsolete or offline source snapshots before they enter the editor.</summary>
        /// <param name="browser">The cursor that provided this source.</param>
        /// <param name="token">The active search lifetime.</param>
        /// <exception cref="OperationCanceledException">The query changed.</exception>
        /// <exception cref="DataStoreException">The account or snapshot is stale.</exception>
        private void CheckSource(NutritionLibraryViewModel browser, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!_model.CurrentAccount || _model.LocalFoodsChanged || browser.Cached || browser.LocalFoodsChanged)
            {
                throw new DataStoreException("Refresh the library before selecting a source.");
            }
        }

        /// <summary>Resolves full recipe details before changing the current selection.</summary>
        /// <param name="browser">The source library.</param>
        /// <param name="choice">The requested row.</param>
        /// <param name="token">The active query lifetime.</param>
        /// <returns>The selection task.</returns>
        private async Task ChooseAsync(NutritionLibraryViewModel browser, NutritionChoice choice, CancellationToken token)
        {
            if (_selecting || _saving || !_model.CurrentAccount || token.IsCancellationRequested)
            {
                return;
            }

            _selecting = true;
            try
            {
                CheckSource(browser, token);
                var source = await browser.ReadDetailAsync(choice, token);
                CheckSource(browser, token);
                SelectSource(source ?? throw new DataStoreException("This source is unavailable."));
                _query.Text = "";
                ClearResults();
            }
            catch (Exception error)
            {
                if (!token.IsCancellationRequested)
                {
                    _results.Children.Add(Text(Error(error)));
                }
            }
            finally
            {
                if (!token.IsCancellationRequested)
                {
                    _selecting = false;
                }
            }
        }
    }
}
