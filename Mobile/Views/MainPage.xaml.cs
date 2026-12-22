using System.Collections.ObjectModel;
using System.Globalization;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Data.Local;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.DTO;

namespace MomentumGroves.Mobile.Views;

/// <summary>
/// Provides the private food entry screen.
/// </summary>
public partial class MainPage : ContentPage
{
    private readonly IFoodStore _storage;
    private readonly DataProvider _provider;
    private readonly OpenFoodFactsService _openFoodFacts;
    private readonly List<FoodRow> _foods = [];
    private ObservableCollection<FoodRow> _visibleFoods = [];
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private CancellationTokenSource? _refresh, _search, _lookup;
    private bool _visible, _loaded, _openingScanner;
    private DateTimeOffset _lastLoaded;
    private int _accountRevision, _localRevision;
    private string _filter = "";
    private static readonly TimeSpan FoodFreshness = TimeSpan.FromMinutes(1);

    private sealed record FoodRow(FoodDto Food, string Title, string Details);
    private FoodDto? _editing;
    private Guid _requestId = Guid.NewGuid();
    private bool _saving, _refreshAfterMutation;

    /// <summary>
    /// Initializes the food entry screen.
    /// </summary>
    public MainPage(IFoodStore storage, OpenFoodFactsService openFoodFacts, DataProvider provider)
    {
        InitializeComponent();
        _storage = storage;
        _provider = provider;
        _openFoodFacts = openFoodFacts;
        UnitInput.SelectedIndex = 0;
        FoodsList.ItemsSource = _visibleFoods;
        _accountRevision = provider.AccountRevision;
    }

    /// <summary>Prepares a food destination before it appears.</summary>
    /// <param name="list">Whether the saved food list should be displayed.</param>
    public void SelectFoodPanel(bool list)
    {
        if (list)
        {
            ShowList();
        }
        else
        {
            if (_editing != null)
            {
                ClearForm();
            }
            ShowCreate();
        }
    }

    /// <summary>
    /// Restores the active tab and refreshes the saved list when needed.
    /// </summary>
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _visible = true;
        if (_accountRevision != _provider.AccountRevision)
        {
            _accountRevision = _provider.AccountRevision;
            _foods.Clear();
            _visibleFoods.Clear();
            _loaded = false;
            ClearForm();
        }

        if (_storage is LocalFoodStore local && local.SyncRevision != _localRevision)
        {
            _loaded = false;
        }
        if (ListPanel.IsVisible && NeedsRefresh)
        {
            await RefreshAsync();
        }
    }

    protected override void OnDisappearing()
    {
        _visible = false;
        _refresh?.Cancel();
        _search?.Cancel();
        _lookup?.Cancel();
        ScanStatus.IsVisible = false;
        base.OnDisappearing();
    }

    /// <summary>
    /// Opens the camera and fills the existing form after a successful lookup.
    /// </summary>
    /// <param name="sender">The initiating control.</param>
    /// <param name="e">The button event arguments.</param>
    private async void ScanBarcodeClicked(object sender, EventArgs e)
    {
        await ScanAsync();
    }

    /// <summary>Opens the shared barcode workflow for an active creation form.</summary>
    /// <returns>The camera permission and navigation task.</returns>
    public async Task ScanAsync()
    {
        if (!_visible || _openingScanner || _saving)
        {
            return;
        }

        if (!HasCamera())
        {
            await DisplayAlert("Camera unavailable", "Enter the food manually on this device.", "OK");
            return;
        }

        _openingScanner = true;
        PermissionStatus permission;
        try
        {
            permission = await Permissions.RequestAsync<Permissions.Camera>();
        }
        finally
        {
            _openingScanner = false;
        }

        if (!_visible)
        {
            return;
        }
        if (permission != PermissionStatus.Granted)
        {
            await DisplayAlert("Camera access", "Allow camera access to scan barcodes.", "OK");
            return;
        }

        var scanner = new BarcodeScannerPage();
        scanner.BarcodeScanned += OnScanned;
        _openingScanner = true;
        try
        {
            await Navigation.PushModalAsync(Nutrition.NutritionLayout.Navigation(scanner));
        }
        finally
        {
            _openingScanner = false;
        }

        async void OnScanned(object? sender, string barcode)
        {
            scanner.BarcodeScanned -= OnScanned;
            if (Navigation.ModalStack.LastOrDefault() is not NavigationPage modal || modal.CurrentPage != scanner)
            {
                return;
            }
            await Navigation.PopModalAsync();
            if (!_visible)
            {
                return;
            }
            await LookupBarcodeAsync(barcode);
        }
    }

    /// <summary>
    /// Loads a scanned product and applies it only while the request is current.
    /// </summary>
    /// <param name="barcode">The scanned product identifier.</param>
    /// <returns>The lookup and form update task.</returns>
    private async Task LookupBarcodeAsync(string barcode)
    {
        var previous = _lookup;
        using var request = new CancellationTokenSource();
        _lookup = request;
        ScanStatus.IsVisible = true;
        ScanStatus.Text = "Looking up the barcode in Open Food Facts…";
        try
        {
            if (previous is not null)
            {
                await previous.CancelAsync();
                request.Token.ThrowIfCancellationRequested();
            }

            var product = await _openFoodFacts.LookupAsync(barcode, request.Token);
            if (!_visible || request.IsCancellationRequested)
            {
                return;
            }
            if (product is null)
            {
                ScanStatus.Text = "Product not found. You can enter it manually.";
                return;
            }

            _editing = null;
            _requestId = Guid.NewGuid();
            NameInput.Text = product.Name;
            UnitInput.SelectedIndex = product.Unit == "ml" ? 1 : 0;
            KcalInput.Text = product.Kcal.ToString(CultureInfo.InvariantCulture);
            ProteinInput.Text = product.Protein.ToString(CultureInfo.InvariantCulture);
            CarbsInput.Text = product.Carbs.ToString(CultureInfo.InvariantCulture);
            FatInput.Text = product.Fat.ToString(CultureInfo.InvariantCulture);
            FiberInput.Text = product.Fiber?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            ScanStatus.Text = "Check the nutrition values and unit before saving.";
        }
        catch (Exception ex)
        {
            if (_visible && !request.IsCancellationRequested)
            {
                ScanStatus.Text = "Lookup failed. " + ex.Message;
            }
        }
        finally
        {
            if (_lookup == request)
            {
                _lookup = null;
            }
        }
    }

    /// <summary>
    /// Saves the entered food after validation.
    /// </summary>
    /// <param name="sender">The initiating control.</param>
    /// <param name="e">The button event arguments.</param>
    private async void SaveClicked(object sender, EventArgs e)
    {
        if (_saving)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(NameInput.Text))
        {
            await DisplayAlert("Missing name", "Enter the food name.", "OK");
            return;
        }

        if (!TryNumber(KcalInput.Text, out var kcal) || !TryNumber(ProteinInput.Text, out var protein) ||
            !TryNumber(CarbsInput.Text, out var carbs) || !TryNumber(FatInput.Text, out var fat))
        {
            await DisplayAlert("Invalid values",
                "Enter zero or a positive number for calories, protein, carbs, and fat.", "OK");
            return;
        }

        double? fiber = null;
        if (!string.IsNullOrWhiteSpace(FiberInput.Text))
        {
            if (!TryNumber(FiberInput.Text, out var fiberValue))
            {
                await DisplayAlert("Invalid value", "Enter zero or a positive number for fiber.", "OK");
                return;
            }

            fiber = fiberValue;
        }

        var food = new FoodDto
        {
            Id = _editing?.Id ?? _requestId,
            CloudId = _editing?.CloudId,
            CloudVersion = _editing?.CloudVersion,
            Name = NameInput.Text.Trim(),
            Unit = UnitInput.SelectedIndex == 1 ? "ml" : "g",
            Kcal = kcal,
            Protein = protein,
            Carbs = carbs,
            Fat = fat,
            Fiber = fiber
        };
        await SaveFoodAsync(food);
    }

    /// <summary>
    /// Saves the validated food and updates the list only for the initiating account.
    /// </summary>
    /// <param name="food">The validated food with its original request identity.</param>
    /// <returns>The save and deferred refresh task.</returns>
    private async Task SaveFoodAsync(FoodDto food)
    {
        var account = _provider.AccountRevision;
        BeginMutation();
        try
        {
            var saved = await Task.Run(() => _storage.SaveAsync(food), CancellationToken.None);
            if (account == _provider.AccountRevision)
            {
                ClearForm();
                if (saved is not null)
                {
                    UpsertFood(saved);
                }
                else
                {
                    RemoveFood(food.Id);
                    _loaded = false;
                }
            }
        }
        catch (Exception exception)
        {
            if (_visible && account == _provider.AccountRevision)
            {
                await DisplayAlert("Error", exception is DataStoreException ? exception.Message : "Couldn't save the food.", "OK");
            }
        }
        finally
        {
            await EndMutationAsync();
        }
    }

    /// <summary>
    /// Validates a nonnegative numeric field.
    /// </summary>
    /// <param name="value">The text entered in the nutrition field.</param>
    /// <param name="number">The parsed value when the text is numeric.</param>
    /// <returns>True when the field is valid.</returns>
    private static bool TryNumber(string? value, out double number)
    {
        var normalized = (value ?? string.Empty).Trim().Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out number) &&
               NutrientValue.IsNonNegative(number);
    }

    /// <summary>
    /// Clears the current food form.
    /// </summary>
    private void ClearClicked(object sender, EventArgs e)
    {
        _lookup?.Cancel();
        ScanStatus.IsVisible = false;
        ClearForm();
    }

    /// <summary>
    /// Resets input fields.
    /// </summary>
    private void ClearForm()
    {
        _editing = null;
        _requestId = Guid.NewGuid();
        NameInput.Text = string.Empty;
        UnitInput.SelectedIndex = 0;
        KcalInput.Text = string.Empty;
        ProteinInput.Text = string.Empty;
        CarbsInput.Text = string.Empty;
        FatInput.Text = string.Empty;
        FiberInput.Text = string.Empty;
    }

    /// <summary>
    /// Updates the food list after a search.
    /// </summary>
    private async void SearchChanged(object sender, TextChangedEventArgs e)
    {
        var previous = _search;
        using var request = new CancellationTokenSource();
        _search = request;
        try
        {
            if (previous is not null)
            {
                await previous.CancelAsync();
                request.Token.ThrowIfCancellationRequested();
            }

            await Task.Delay(250, request.Token);
            if (_visible && ListPanel.IsVisible && !request.IsCancellationRequested)
            {
                ApplySearch();
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // A superseded request must leave the current list intact.
        }
        finally
        {
            if (_search == request)
            {
                _search = null;
            }
        }
    }

    /// <summary>
    /// Refreshes the visible food list unless a write or another refresh is active.
    /// </summary>
    /// <returns>The guarded list refresh task.</returns>
    private async Task RefreshAsync()
    {
        if (!_visible || !ListPanel.IsVisible || _refresh is { IsCancellationRequested: false })
        {
            return;
        }
        if (_saving)
        {
            _refreshAfterMutation = true;
            return;
        }

        using var request = new CancellationTokenSource();
        _refresh = request;
        var account = _provider.AccountRevision;
        var localRevision = (_storage as LocalFoodStore)?.SyncRevision ?? 0;
        try
        {
            List<FoodRow> foods;
            await _refreshGate.WaitAsync(request.Token);
            try
            {
                foods = await Task.Run(async () => (await _storage.GetFoodsAsync(request.Token))
                    .OrderBy(food => food.Name).Select(CreateRow).ToList(), request.Token);
            }
            finally
            {
                _refreshGate.Release();
            }
            if (request.IsCancellationRequested || !_visible || account != _provider.AccountRevision)
            {
                return;
            }

            ApplyFoodRows(foods, localRevision);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // A superseded request must leave the current list intact.
        }
        catch (Exception exception)
        {
            if (!request.IsCancellationRequested && _visible && account == _provider.AccountRevision)
            {
                await DisplayAlert("Error", exception is DataStoreException ? exception.Message : "Couldn't load saved foods.", "OK");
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
    /// Replaces the displayed foods and clears an edit whose local row disappeared.
    /// </summary>
    /// <param name="foods">The current account rows in display order.</param>
    /// <param name="localRevision">The local synchronization revision captured before the read.</param>
    private void ApplyFoodRows(List<FoodRow> foods, int localRevision)
    {
        _foods.Clear();
        _foods.AddRange(foods);
        _loaded = true;
        _lastLoaded = DateTimeOffset.UtcNow;
        _localRevision = localRevision;
        if (_editing is { CloudId: null } editing && _foods.All(row => row.Food.Id != editing.Id))
        {
            ClearForm();
        }
        ApplySearch();
    }

    private bool NeedsRefresh => !_loaded ||
        _provider.IsCloud && DateTimeOffset.UtcNow - _lastLoaded >= FoodFreshness;

    private FoodRow CreateRow(FoodDto food) => new(food, food.Name + _provider.FoodSuffix,
        $"{food.Kcal:0.#} kcal · P {food.Protein:0.#} · C {food.Carbs:0.#} · F {food.Fat:0.#} per 100 {food.Unit}");

    private bool Matches(FoodRow row) => row.Food.Name.Contains(_filter, StringComparison.OrdinalIgnoreCase);

    private void ApplySearch()
    {
        _filter = SearchInput.Text?.Trim() ?? "";
        _visibleFoods = new(_foods.Where(Matches));
        FoodsList.ItemsSource = _visibleFoods;
    }

    private void RemoveFood(Guid id)
    {
        var index = _foods.FindIndex(row => row.Food.Id == id);
        if (index < 0)
            return;

        var row = _foods[index];
        _foods.RemoveAt(index);
        _visibleFoods.Remove(row);
    }

    private void UpsertFood(FoodDto food)
    {
        RemoveFood(food.Id);
        var row = CreateRow(food);
        var index = _foods.BinarySearch(row, Comparer<FoodRow>.Create((left, right) =>
            StringComparer.CurrentCulture.Compare(left.Food.Name, right.Food.Name)));
        index = index < 0 ? ~index : index;
        _foods.Insert(index, row);
        if (Matches(row))
            _visibleFoods.Insert(_foods.Take(index).Count(Matches), row);
    }

    private void EditFoodClicked(object sender, EventArgs e)
    {
        if (!_saving && sender is Button { BindingContext: FoodRow row })
            EditFood(row.Food);
    }

    private async void DeleteFoodClicked(object sender, EventArgs e)
    {
        if (!_saving && sender is Button { BindingContext: FoodRow row })
            await DeleteFoodAsync(row.Food);
    }

    private void BeginMutation()
    {
        _saving = true;
        _lookup?.Cancel();
        _refresh?.Cancel();
        CreatePanel.IsEnabled = false;
    }

    private async Task EndMutationAsync()
    {
        _saving = false;
        CreatePanel.IsEnabled = true;
        if (_refreshAfterMutation)
        {
            _refreshAfterMutation = false;
            await RefreshAsync();
        }
    }

    /// <summary>
    /// Populates the form for editing.
    /// </summary>
    private void EditFood(FoodDto food)
    {
        _lookup?.Cancel();
        _editing = food;
        NameInput.Text = food.Name;
        UnitInput.SelectedIndex = food.Unit == "ml" ? 1 : 0;
        KcalInput.Text = food.Kcal.ToString(CultureInfo.InvariantCulture);
        ProteinInput.Text = food.Protein.ToString(CultureInfo.InvariantCulture);
        CarbsInput.Text = food.Carbs.ToString(CultureInfo.InvariantCulture);
        FatInput.Text = food.Fat.ToString(CultureInfo.InvariantCulture);
        FiberInput.Text = food.Fiber?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        ShowCreate();
    }

    /// <summary>
    /// Deletes a food after confirmation.
    /// </summary>
    private async Task DeleteFoodAsync(FoodDto food)
    {
        var account = _provider.AccountRevision;
        if (!await DisplayAlert("Delete food", $"Delete {food.Name}?", "Delete", "Cancel") ||
            !_visible || _saving || account != _provider.AccountRevision)
            return;

        BeginMutation();
        try
        {
            await Task.Run(() => _storage.DeleteAsync(food), CancellationToken.None);
            if (account == _provider.AccountRevision)
            {
                if (_editing?.Id == food.Id)
                    ClearForm();
                RemoveFood(food.Id);
            }
        }
        catch (Exception exception)
        {
            if (_visible && account == _provider.AccountRevision)
                await DisplayAlert("Error", exception is DataStoreException ? exception.Message : "Couldn't delete the food.", "OK");
        }
        finally
        {
            await EndMutationAsync();
        }
    }

    /// <summary>Displays the food creation tab.</summary>
    private void ShowCreateClicked(object sender, EventArgs e) => ShowCreate();

    /// <summary>Displays the locally stored foods tab.</summary>
    /// <param name="sender">The saved foods button.</param>
    /// <param name="e">The button event.</param>
    private async void ShowListClicked(object sender, EventArgs e)
    {
        ShowList();
        if (NeedsRefresh)
        {
            await RefreshAsync();
        }
    }

    /// <summary>Shows saved foods with the previous search filter.</summary>
    private void ShowList()
    {
        CreateScroll.IsVisible = false;
        ListPanel.IsVisible = true;
        CreateTab.SetDynamicResource(Button.BackgroundColorProperty, "CardColor");
        CreateTab.SetDynamicResource(Button.TextColorProperty, "InkColor");
        ListTab.SetDynamicResource(Button.BackgroundColorProperty, "AccentColor");
        ListTab.SetDynamicResource(Button.TextColorProperty, "CanvasColor");
        if (_filter != (SearchInput.Text?.Trim() ?? ""))
        {
            ApplySearch();
        }
    }

    private async void RefreshClicked(object sender, EventArgs e) => await RefreshAsync();

    /// <summary>Displays the food form and stops outstanding list and lookup work.</summary>
    private void ShowCreate()
    {
        _search?.Cancel();
        _refresh?.Cancel();
        _lookup?.Cancel();
        CreateScroll.IsVisible = true;
        ListPanel.IsVisible = false;
        CreateTab.SetDynamicResource(Button.BackgroundColorProperty, "AccentColor");
        CreateTab.SetDynamicResource(Button.TextColorProperty, "CanvasColor");
        ListTab.SetDynamicResource(Button.BackgroundColorProperty, "CardColor");
        ListTab.SetDynamicResource(Button.TextColorProperty, "InkColor");
    }

}
