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
    private CancellationTokenSource? _lookup;
    private bool _visible, _openingScanner;
    private int _accountRevision;
    private FoodDto? _editing;
    private int _editRevision;
    private Guid _requestId = Guid.NewGuid();
    private bool _saving;

    /// <summary>
    /// Initializes the food entry screen.
    /// </summary>
    /// <param name="storage">The selected provider's food store.</param>
    /// <param name="openFoodFacts">The barcode lookup service.</param>
    /// <param name="provider">The active account and provider.</param>
    public MainPage(IFoodStore storage, OpenFoodFactsService openFoodFacts, DataProvider provider)
    {
        InitializeComponent();
        _storage = storage;
        _provider = provider;
        _openFoodFacts = openFoodFacts;
        UnitInput.SelectedIndex = 0;
        _accountRevision = provider.AccountRevision;
    }

    /// <summary>Clears the draft if the active account changed.</summary>
    protected override void OnAppearing()
    {
        base.OnAppearing();
        _visible = true;
        if (_accountRevision != _provider.AccountRevision)
        {
            _accountRevision = _provider.AccountRevision;
            ClearForm();
        }
    }

    /// <summary>Cancels a lookup when leaving the form.</summary>
    protected override void OnDisappearing()
    {
        _visible = false;
        _lookup?.Cancel();
        FormStatus.IsVisible = false;
        base.OnDisappearing();
    }

    /// <summary>Keeps the active form attached while the provider confirms a save.</summary>
    /// <returns>Whether navigation should be suppressed.</returns>
    protected override bool OnBackButtonPressed()
    {
        return _saving || base.OnBackButtonPressed();
    }

    /// <summary>Opens the shared barcode workflow for an active creation form.</summary>
    /// <returns>The camera permission and navigation task.</returns>
    public async Task ScanAsync()
    {
        if (!_visible || _openingScanner || _saving || _editing != null)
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
        FormStatus.IsVisible = true;
        FormStatus.Text = "Looking up the barcode in Open Food Facts…";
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
                FormStatus.Text = "Product not found. You can enter it manually.";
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
            FormStatus.Text = "Check the nutrition values and unit before saving.";
        }
        catch (Exception ex)
        {
            if (_visible && !request.IsCancellationRequested)
            {
                FormStatus.Text = "Lookup failed. " + ex.Message;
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
        if (_saving || _accountRevision != _provider.AccountRevision)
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
    /// Saves the validated food unless PC sync already acknowledged a retained local edit.
    /// </summary>
    /// <param name="food">The validated food with its original request identity.</param>
    /// <returns>The guarded save task.</returns>
    private async Task SaveFoodAsync(FoodDto food)
    {
        var account = _provider.AccountRevision;
        _saving = true;
        _lookup?.Cancel();
        CreatePanel.IsEnabled = false;
        NavigationPage.SetHasBackButton(this, false);
        try
        {
            await EnsureEditPendingAsync(food);
            await Task.Run(() => _storage.SaveAsync(food), CancellationToken.None);
            if (account == _provider.AccountRevision)
            {
                await FinishFoodSaveAsync();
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
            _saving = false;
            CreatePanel.IsEnabled = true;
            NavigationPage.SetHasBackButton(this, true);
        }
    }

    /// <summary>Checks a retained local edit after PC sync advances.</summary>
    /// <param name="food">The food being saved.</param>
    /// <returns>The pending food lookup when a recheck is needed.</returns>
    /// <exception cref="DataStoreException">The PC already acknowledged the food.</exception>
    private async Task EnsureEditPendingAsync(FoodDto food)
    {
        if (_editing == null || _storage is not LocalFoodStore local || local.SyncRevision == _editRevision)
        {
            return;
        }
        if (!(await local.GetFoodsAsync()).Any(item => item.Id == food.Id))
        {
            throw new DataStoreException("This food has already synced to the PC. Your changes are still in this form.");
        }
    }

    /// <summary>Closes a visible editor or clears the form after saving.</summary>
    /// <returns>The navigation or form reset task.</returns>
    private async Task FinishFoodSaveAsync()
    {
        if (_editing != null && _visible)
        {
            await Navigation.PopAsync();
            return;
        }
        ClearForm();
        FormStatus.Text = "Saved to Food Database.";
        FormStatus.IsVisible = true;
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
    /// Clears a new food or restores the original values of an edit.
    /// </summary>
    /// <param name="sender">The reset button.</param>
    /// <param name="e">The button event.</param>
    private void ClearClicked(object sender, EventArgs e)
    {
        _lookup?.Cancel();
        FormStatus.IsVisible = false;
        if (_editing != null)
        {
            EditFood(_editing);
            return;
        }
        ClearForm();
    }

    /// <summary>
    /// Resets input fields.
    /// </summary>
    private void ClearForm()
    {
        Title = "Manual entry";
        ResetButton.Text = "Clear form";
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
    /// Populates the form and keeps the original PC sync revision when resetting a retained edit.
    /// </summary>
    /// <param name="food">The authorized row with its original concurrency version.</param>
    public void EditFood(FoodDto food)
    {
        Title = "Edit food";
        ResetButton.Text = "Reset changes";
        _lookup?.Cancel();
        if (_editing == null && _storage is LocalFoodStore local)
        {
            _editRevision = local.SyncRevision;
        }
        _editing = food;
        NameInput.Text = food.Name;
        UnitInput.SelectedIndex = food.Unit == "ml" ? 1 : 0;
        KcalInput.Text = food.Kcal.ToString(CultureInfo.InvariantCulture);
        ProteinInput.Text = food.Protein.ToString(CultureInfo.InvariantCulture);
        CarbsInput.Text = food.Carbs.ToString(CultureInfo.InvariantCulture);
        FatInput.Text = food.Fat.ToString(CultureInfo.InvariantCulture);
        FiberInput.Text = food.Fiber?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
    }
}
