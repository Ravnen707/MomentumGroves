using MomentumGroves.Mobile.Views.Nutrition;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Data.Local;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.DTO;
using MomentumGroves.Mobile.Models;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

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
    private readonly Entry _name = Field("Name");
    private readonly NutrientInputs _nutrition = new();
    private readonly Label _basis = Text("", true);
    private readonly Button _food = new() { Text = "Food" };
    private readonly Button _drink = new() { Text = "Drink" };
    private readonly Button _save = new();
    private readonly Button _reset = new() { Text = "Clear form" };
    private string _unit = "g";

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
        _accountRevision = provider.AccountRevision;
        BuildForm();
    }

    /// <summary>Shares the meal editor's labelled fields and unit spacing with barcode and library edits.</summary>
    private void BuildForm()
    {
        _name.MaxLength = 200;
        _food.Clicked += (_, _) => SelectUnit(false);
        _drink.Clicked += (_, _) => SelectUnit(true);
        _save.Clicked += SaveClicked;
        _reset.Clicked += ClearClicked;
        NutritionLayout.StyleAction(_save, true);
        NutritionLayout.StyleAction(_reset);
        SelectUnit(false);
        CreatePanel.Children.Add(NutritionLayout.Section("Item details", NutritionLayout.Row(_food, _drink),
            NutritionLayout.Input("Name", _name)));
        CreatePanel.Children.Add(NutritionLayout.Section("Nutritional values", _basis, _nutrition,
            Text("Blank values are saved as zero.", true)));
        CreatePanel.Children.Add(NutritionLayout.FormActions(Action("Cancel", CancelAsync), _save));
        CreatePanel.Children.Add(_reset);
    }

    /// <summary>Stops any pending lookup and discards the cancelled draft when no write is active.</summary>
    /// <returns>The navigation task.</returns>
    private async Task CancelAsync()
    {
        if (!_saving && !_openingScanner && _visible)
        {
            _lookup?.Cancel();
            ClearForm();
            await Navigation.PopAsync();
        }
    }

    /// <summary>Keeps the selected product type, visible basis and saved unit aligned.</summary>
    /// <param name="drink">Whether this item is measured in millilitres.</param>
    private void SelectUnit(bool drink)
    {
        _unit = drink ? "ml" : "g";
        NutritionLayout.StyleAction(_food, !drink);
        NutritionLayout.StyleAction(_drink, drink);
        _basis.Text = $"Enter nutritional values per 100 {_unit}.";
        _save.Text = drink ? "Save drink" : "Save food";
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
        FormStatus.IsVisible = false;
        base.OnDisappearing();
    }

    /// <summary>Keeps the active form attached while the provider confirms a save.</summary>
    /// <returns>Whether navigation should be suppressed.</returns>
    protected override bool OnBackButtonPressed()
    {
        return _saving || base.OnBackButtonPressed();
    }

    /// <summary>Scans a barcode for the active food draft and restores editing after cancellation or lookup.</summary>
    /// <returns>The permission, capture and product review task.</returns>
    public async Task ScanAsync()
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
            await ScanBarcodeAsync(account, visit);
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

    /// <summary>Opens the camera and accepts results only for the requesting account and form.</summary>
    /// <param name="account">The account revision before requesting permission.</param>
    /// <param name="visit">The current food form visit.</param>
    /// <returns>The barcode capture and lookup task.</returns>
    private async Task ScanBarcodeAsync(int account, int visit)
    {
        if (!await CameraAllowedAsync(visit) || !CurrentDraft(account, visit))
        {
            return;
        }

        var scanner = new FoodScannerPage();
        var cameraVisit = await CaptureAsync(scanner);
        if (cameraVisit is int current && CurrentDraft(account, current) && scanner.Barcode is { } barcode)
        {
            await LookupBarcodeAsync(barcode);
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

    /// <summary>Checks hardware and requests camera access for barcode scanning.</summary>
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

            await ReviewProductAsync(product, request.Token);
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

    /// <summary>Confirms replacement of an existing draft before applying a catalogue match.</summary>
    /// <param name="product">The matched product or null if the barcode was unknown.</param>
    /// <param name="token">Cancels obsolete lookups while the prompt is open.</param>
    /// <returns>The review and form update task.</returns>
    private async Task ReviewProductAsync(ScannedFood? product, CancellationToken token)
    {
        if (product == null)
        {
            FormStatus.Text = "Product not found. Enter the food manually.";
            return;
        }

        var visit = _visit;
        var account = _accountRevision;
        if (!await ConfirmReplacementAsync() || token.IsCancellationRequested || !CurrentDraft(account, visit))
        {
            FormStatus.IsVisible = false;
            return;
        }

        ApplyProduct(product);
    }

    /// <summary>Protects unsaved food names and nutrition values from a barcode replacement.</summary>
    /// <returns>Whether the user accepts replacement or the draft is empty.</returns>
    private async Task<bool> ConfirmReplacementAsync()
    {
        if (string.IsNullOrWhiteSpace(_name.Text) && _nutrition.Empty)
        {
            return true;
        }

        return await DisplayAlert("Replace draft?", "Replace the name, unit and nutrition values?",
            "Replace", "Keep draft");
    }

    /// <summary>Fills the editable food form with the catalogue's original unrounded measurements.</summary>
    /// <param name="product">The reviewed barcode match.</param>
    private void ApplyProduct(ScannedFood product)
    {
        _name.Text = product.Name;
        SelectUnit(product.Unit == "ml");
        _nutrition.SetValues(new Nutrients(product.Kcal, product.Protein, product.Carbs, product.Fat, product.Fiber));
        FormStatus.Text = "Check the unit and values before saving. Blank nutrition fields are saved as zero.";
        FormStatus.IsVisible = true;
    }

    /// <summary>
    /// Saves the entered food after validation.
    /// </summary>
    /// <param name="sender">The initiating control.</param>
    /// <param name="eventArgs">The button event arguments.</param>
    private async void SaveClicked(object sender, EventArgs eventArgs)
    {
        if (_saving || _openingScanner || _accountRevision != _provider.AccountRevision || !_visible)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_name.Text))
        {
            await DisplayAlert("Missing name", "Enter the food name.", "OK");
            return;
        }

        try
        {
            await SaveFoodAsync(CreateFood(ReadFoodInput()));
        }
        catch (DataStoreException)
        {
            await DisplayAlert("Invalid values", "Enter a nonnegative number or leave the field blank.", "OK");
        }
    }

    /// <summary>Builds the food to save while retaining the original identity and concurrency version.</summary>
    /// <param name="values">Validated per-hundred measurements.</param>
    /// <returns>The requested food creation or edit.</returns>
    private FoodDto CreateFood(Nutrients values)
    {
        return new FoodDto
        {
            Id = _editing?.Id ?? _requestId,
            CloudId = _editing?.CloudId,
            CloudVersion = _editing?.CloudVersion,
            Name = _name.Text.Trim(),
            Unit = _unit,
            Kcal = values.Kcal!.Value, Protein = values.Protein!.Value, Carbs = values.Carbs!.Value,
            Fat = values.Fat!.Value, Fiber = values.Fiber
        };
    }

    /// <summary>Parses optional food fields without treating malformed text as a blank.</summary>
    /// <returns>Validated nutrition per 100 g or 100 ml.</returns>
    /// <exception cref="DataStoreException">A supplied measurement is invalid.</exception>
    private Nutrients ReadFoodInput()
    {
        var values = NutrientValue.ResolveInput(_nutrition.Read());
        if (!NutrientValue.IsValid(values))
        {
            throw new DataStoreException("Enter nonnegative nutrition values.");
        }

        return values;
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

    /// <summary>Closes a visible editor or resets the creation form and its originating food browser.</summary>
    /// <returns>The navigation or form reset task.</returns>
    private async Task FinishFoodSaveAsync()
    {
        if (_editing != null)
        {
            if (_visible)
            {
                await Navigation.PopAsync();
            }

            return;
        }

        Navigation.NavigationStack.OfType<NutritionLibraryPage>().LastOrDefault()?.FoodCreated();
        ClearForm();
        FormStatus.Text = "Saved to My Foods.";
        FormStatus.IsVisible = true;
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
        Title = "Create food or drink";
        _reset.Text = "Clear form";
        _editing = null;
        _requestId = Guid.NewGuid();
        _name.Text = string.Empty;
        SelectUnit(false);
        _nutrition.SetValues(null);
    }

    /// <summary>
    /// Populates the form and keeps the original PC sync revision when resetting a retained edit.
    /// </summary>
    /// <param name="food">The authorized row with its original concurrency version.</param>
    public void EditFood(FoodDto food)
    {
        Title = "Edit food";
        _reset.Text = "Reset changes";
        _lookup?.Cancel();
        if (_editing == null && _storage is LocalFoodStore local)
        {
            _editRevision = local.SyncRevision;
        }

        _editing = food;
        _name.Text = food.Name;
        SelectUnit(food.Unit == "ml");
        _nutrition.SetValues(new Nutrients(food.Kcal, food.Protein, food.Carbs, food.Fat, food.Fiber));
    }
}
