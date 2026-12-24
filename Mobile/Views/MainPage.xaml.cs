using System.Globalization;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Data.Local;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.DTO;
using MomentumGroves.Mobile.Models;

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
    private int _visit;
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
        foreach (var input in new[] { KcalInput, ProteinInput, CarbsInput, FatInput, FiberInput, ServingInput })
        {
            input.TextChanged += NutritionChanged;
        }

        UnitInput.SelectedIndexChanged += (_, _) =>
        {
            if (_createServing)
            {
                ServingInput.Text = "";
                UpdatePortionPreview();
            }
        };
    }

    /// <summary>Limits decimal input without changing a comma separator while typing.</summary>
    /// <param name="sender">The edited field.</param>
    /// <param name="args">Old and new input.</param>
    private void NutritionChanged(object? sender, TextChangedEventArgs args)
    {
        if (sender is Entry input)
        {
            Nutrition.NutritionControls.LimitDecimals(input);
        }

        UpdatePortionPreview();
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
        _visit++;
        _visible = false;
        _lookup?.Cancel();
        FormStatus.IsVisible = _createServing;
        base.OnDisappearing();
    }

    /// <summary>Keeps the active form attached while the provider confirms a save.</summary>
    /// <returns>Whether navigation should be suppressed.</returns>
    protected override bool OnBackButtonPressed()
    {
        return _saving || base.OnBackButtonPressed();
    }

    /// <summary>Runs a single focused camera session against the active food draft.</summary>
    /// <param name="mode">The requested recognition mode.</param>
    /// <returns>The permission, capture and review task.</returns>
    public async Task ScanAsync(FoodScan mode = FoodScan.Barcode)
    {
        if (!_visible || _openingScanner || _saving || _editing != null)
        {
            return;
        }

        _openingScanner = true;
        CreatePanel.IsEnabled = false;
        var account = _accountRevision;
        var visit = _visit;
        try
        {
            if (!await CameraAllowedAsync(visit) || !CurrentDraft(account, visit))
            {
                return;
            }

            var scanner = new FoodScannerPage(mode);
            var cameraVisit = await CaptureAsync(scanner);
            if (cameraVisit == null || !CurrentDraft(account, cameraVisit.Value))
            {
                return;
            }

            if (scanner.Barcode is { } barcode)
            {
                await LookupBarcodeAsync(barcode);
            }
            else
            {
                await ReviewLabelAsync(scanner.Columns, account, cameraVisit.Value);
            }
        }
        catch (Exception)
        {
            if (CurrentDraft(account, _visit))
            {
                await DisplayAlert("Scanner unavailable", "Try scanning again or enter the food manually.", "OK");
            }
        }
        finally
        {
            _openingScanner = false;
            CreatePanel.IsEnabled = true;
        }
    }

    /// <summary>Checks that an asynchronous result still belongs to this form and account.</summary>
    /// <param name="account">Original account revision.</param>
    /// <param name="visit">Original form visit.</param>
    /// <returns>Whether the form may receive the result.</returns>
    private bool CurrentDraft(int account, int visit)
    {
        return _visible && _visit == visit && _accountRevision == account && _provider.AccountRevision == account &&
               Window?.Page is HomePage home && home.CurrentPage == this;
    }

    /// <summary>Checks hardware and requests camera access for either scanner.</summary>
    /// <param name="visit">The requesting form visit.</param>
    /// <returns>Whether the camera can be opened.</returns>
    private async Task<bool> CameraAllowedAsync(int visit)
    {
        if (!HasCamera())
        {
            await DisplayAlert("Camera unavailable", "Enter the food manually on this device.", "OK");
            return false;
        }

        var permission = await Permissions.RequestAsync<Permissions.Camera>();
        if (permission == PermissionStatus.Granted)
        {
            return true;
        }

        if (CurrentDraft(_accountRevision, visit))
        {
            await DisplayAlert("Camera access", "Allow camera access to scan or enter the food manually.", "OK");
        }

        return false;
    }

    /// <summary>Closes only the modal owned by this request after successful recognition.</summary>
    /// <param name="scanner">The single-use camera page.</param>
    /// <returns>The form visit after presenting the camera, or null on cancellation.</returns>
    private async Task<int?> CaptureAsync(FoodScannerPage scanner)
    {
        var modal = Nutrition.NutritionLayout.Navigation(scanner);
        await Navigation.PushModalAsync(modal);
        var visit = _visit;
        if (!await scanner.Result || Navigation.ModalStack.LastOrDefault() != modal || modal.CurrentPage != scanner)
        {
            return null;
        }

        await Navigation.PopModalAsync();
        return visit;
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
            if (!_visible || request.IsCancellationRequested || _provider.AccountRevision != _accountRevision)
            {
                return;
            }

            if (product is null)
            {
                FormStatus.Text =
                    "Product not found. Return to Foods to scan the nutrition label or enter it manually.";
                return;
            }

            var visit = _visit;
            if (!await ConfirmReplacementAsync(true) || request.IsCancellationRequested ||
                !CurrentDraft(_accountRevision, visit))
            {
                FormStatus.IsVisible = false;
                return;
            }

            NameInput.Text = product.Name;
            ApplyScan(new LabelColumn(false, 100, product.Unit, product.Kcal, product.Protein, product.Carbs,
                product.Fat, product.Fiber));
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
        if (_saving || _openingScanner || _accountRevision != _provider.AccountRevision || !_visible)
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
        if (UnitInput.SelectedIndex < 0 || _createServing && !ApplyPortion(food))
        {
            await DisplayAlert("Check quantity", "Select the unit and enter a positive serving quantity.", "OK");
            return;
        }

        await SaveFoodAsync(food);
    }

    /// <summary>Converts a serving-only scan after the user has reviewed the printed values.</summary>
    /// <param name="food">Validated fields to save in My Foods.</param>
    /// <returns>Whether a valid portion is ready for the linked serving.</returns>
    private bool ApplyPortion(FoodDto food)
    {
        if (!TryNumber(ServingInput.Text, out var quantity) || quantity <= 0)
        {
            return false;
        }

        if (_portionValues)
        {
            var values = NormalizedFood(quantity, food.Unit);
            food.Kcal = values.Kcal!.Value;
            food.Protein = values.Protein!.Value;
            food.Carbs = values.Carbs!.Value;
            food.Fat = values.Fat!.Value;
            food.Fiber = values.Fibre;
        }

        return NutrientValue.IsNonNegative(food.Kcal) && NutrientValue.IsNonNegative(food.Protein) &&
               NutrientValue.IsNonNegative(food.Carbs) && NutrientValue.IsNonNegative(food.Fat) &&
               (food.Fiber == null || NutrientValue.IsNonNegative(food.Fiber.Value));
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
            var saved = await Task.Run(() => _storage.SaveAsync(food), CancellationToken.None);
            if (account == _provider.AccountRevision)
            {
                await FinishFoodSaveAsync(saved ?? food);
            }
        }
        catch (Exception exception)
        {
            if (_visible && account == _provider.AccountRevision)
            {
                await DisplayAlert("Error",
                    exception is DataStoreException ? exception.Message : "Couldn't save the food.", "OK");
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
            throw new DataStoreException(
                "This food has already synced to the PC. Your changes are still in this form.");
        }
    }

    /// <summary>Closes a visible editor or clears the form after saving.</summary>
    /// <param name="saved">The acknowledged source for any requested serving.</param>
    /// <returns>The navigation or form reset task.</returns>
    private async Task FinishFoodSaveAsync(FoodDto saved)
    {
        if (_editing != null && _visible)
        {
            await Navigation.PopAsync();
            return;
        }

        var createServing = _createServing;
        var quantity = TryNumber(ServingInput.Text, out var amount) ? amount : (double?)null;
        ClearForm();
        FormStatus.Text = "Saved to My Foods.";
        FormStatus.IsVisible = true;
        if (createServing && _visible && Window?.Page is HomePage home)
        {
            try
            {
                await home.OpenServingAsync(this, saved, quantity);
            }
            catch (Exception)
            {
                FormStatus.Text = "Food saved. Open Manual entry → Create Serving to finish.";
            }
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
        return double.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number) &&
               ServingRules.Field(number) == number &&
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
        ResetServingIntent();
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
        KcalInput.Text = FormatField(food.Kcal);
        ProteinInput.Text = FormatField(food.Protein);
        CarbsInput.Text = FormatField(food.Carbs);
        FatInput.Text = FormatField(food.Fat);
        FiberInput.Text = FormatField(food.Fiber);
    }
}
