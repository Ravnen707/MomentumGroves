using System.Net;
using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Service;

namespace MomentumGroves.Mobile.Views;

public sealed class PcSyncPage : ContentPage
{
    private readonly SyncService _foodSync;
    private readonly TrainingSyncService _trainingSync;

    private readonly Entry _address = new()
    {
        Placeholder = "https://pc.example.com:5443", Keyboard = Keyboard.Url,
    };

    private readonly Entry _key = new() { IsPassword = true };
    private readonly Entry _fingerprint = new() { IsSpellCheckEnabled = false };

    private readonly Button _sync = new()
    {
        Text = "Sync now"
    };

    private readonly Label _status = Nutrition.NutritionControls.Text("", true);
    private CancellationTokenSource? _activeSync;
    private bool _initialized;
    private readonly bool _canSync;

    /// <summary>Displays the paired PC connection and available sync actions.</summary>
    /// <param name="foodSync">The service for transferring saved foods.</param>
    /// <param name="trainingSync">The service for synchronizing training data.</param>
    /// <param name="provider">The active data provider.</param>
    public PcSyncPage(SyncService foodSync, TrainingSyncService trainingSync, DataProvider provider)
    {
        Nutrition.NutritionLayout.StyleAction(_sync, primary: true);
        _foodSync = foodSync;
        _trainingSync = trainingSync;
        _canSync = !provider.IsCloud;
        Title = _canSync ? "Sync to PC" : "PC settings";
        if (!_canSync)
        {
            _sync.Text = "Save PC settings";
            _key.Placeholder = "Optional sync key for catalogue search";
            _address.TextChanged += (_, _) => _key.Text = "";
            _fingerprint.TextChanged += (_, _) => _key.Text = "";
        }
        SemanticProperties.SetDescription(_address, "PC HTTPS address");
        SemanticProperties.SetDescription(_key, "Sync key");
        SemanticProperties.SetDescription(_fingerprint, "PC certificate SHA-256 fingerprint");
        _sync.Clicked += async (_, _) => await SyncAsync();
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 24, Spacing = 12,
                Children =
                {
                    new Label { Text = "PC HTTPS address" }, _address,
                    new Label { Text = _canSync ? "Sync key" : "Catalogue sync key (optional)" }, _key,
                    new Label
                    {
                        Text = "Certificate fingerprint (for a private certificate)",
                    },
                    _fingerprint, _sync, _status
                }
            }
        };
    }

    /// <summary>
    /// Loads saved settings once per visit so returning to this stack preserves edited fields.
    /// </summary>
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        _address.Text = _foodSync.Address;
        _fingerprint.Text = _foodSync.CertificateFingerprint;
        _key.Text = "";
        _status.Text = "";
        _address.IsEnabled = _fingerprint.IsEnabled = _key.IsEnabled = _sync.IsEnabled = false;
        try
        {
            _key.Text = _canSync ? await _foodSync.GetSecretAsync() : await _foodSync.CatalogueKeyAsync();
        }
        catch (Exception)
        {
            _status.Text = "Couldn't read the saved sync key. Enter it again.";
        }
        finally
        {
            _address.IsEnabled = _fingerprint.IsEnabled = _key.IsEnabled = _sync.IsEnabled = true;
        }
    }

    /// <summary>
    /// Cancels an active transfer when the page leaves the screen.
    /// </summary>
    protected override void OnDisappearing()
    {
        _activeSync?.Cancel();
        base.OnDisappearing();
    }

    /// <summary>
    /// Keeps back navigation disabled until the current transfer has settled.
    /// </summary>
    /// <returns>Whether the back action was handled.</returns>
    protected override bool OnBackButtonPressed()
    {
        return _activeSync is not null || base.OnBackButtonPressed();
    }

    /// <summary>
    /// Saves PC settings and shares a page-scoped cancellation token across both standalone transfers.
    /// </summary>
    /// <returns>The completion of both sections and restoration of the page controls.</returns>
    private async Task SyncAsync()
    {
        if (_activeSync is not null)
        {
            return;
        }

        var address = _address.Text?.Trim() ?? "";
        var key = _key.Text?.Trim() ?? "";
        var fingerprint = SyncService.NormalizeFingerprint(_fingerprint.Text ?? "");
        if (!ValidateSettings(address, key, fingerprint))
        {
            return;
        }

        using var request = new CancellationTokenSource();
        _activeSync = request;
        var token = request.Token;
        _address.IsEnabled = _key.IsEnabled = _fingerprint.IsEnabled = _sync.IsEnabled = false;
        NavigationPage.SetHasBackButton(this, false);
        _status.Text = "Syncing with the PC…";
        try
        {
            if (_canSync)
            {
                await _foodSync.SaveSecretAsync(key);
            }
            else
            {
                await _foodSync.SaveCatalogueKeyAsync(address, fingerprint, key);
            }

            _foodSync.Address = address;
            _foodSync.CertificateFingerprint = fingerprint;
            if (!_canSync)
            {
                _status.Text = "Saved. The full editor still requires the PC to be online.";
                return;
            }

            token.ThrowIfCancellationRequested();
            var results = await Task.WhenAll(
                SyncSectionAsync("Food", token, () => TransferFoodsAsync(token)),
                SyncSectionAsync("Training", token, () => SyncTrainingAsync(token)));
            _status.Text = string.Join(Environment.NewLine, results);
        }
        catch (OperationCanceledException error)
            when (token.IsCancellationRequested && error.InnerException is not TimeoutException)
        {
            _status.Text = "Sync stopped. Unconfirmed changes remain on this phone.";
        }
        catch (Exception)
        {
            _status.Text = "Couldn't save the sync settings. Pending changes are still saved.";
        }
        finally
        {
            NavigationPage.SetHasBackButton(this, true);
            _address.IsEnabled = _key.IsEnabled = _fingerprint.IsEnabled = _sync.IsEnabled = true;
            _activeSync = null;
        }
    }

    /// <summary>Transfers pending foods and reports the PC acknowledgement.</summary>
    /// <param name="token">The active sync cancellation token.</param>
    /// <returns>The food transfer summary.</returns>
    private async Task<string> TransferFoodsAsync(CancellationToken token)
    {
        var result = await _foodSync.TransferAsync(token);
        return result.sent == 0 ? "There were no pending foods." : $"Added {result.imported}. Already on PC: {result.skipped}.";
    }

    /// <summary>Synchronizes training and reports unresolved weight conflicts.</summary>
    /// <param name="token">The active sync cancellation token.</param>
    /// <returns>The training sync summary.</returns>
    private async Task<string> SyncTrainingAsync(CancellationToken token)
    {
        var conflicts = await _trainingSync.SyncAsync(token);
        return conflicts == 0 ? "Up to date." : $"Synced. Review {conflicts} unresolved weights in Training.";
    }

    /// <summary>
    /// Checks the PC connection settings and displays the first validation error.
    /// </summary>
    /// <param name="address">The trimmed PC address.</param>
    /// <param name="key">The supplied sync key.</param>
    /// <param name="fingerprint">The normalized certificate fingerprint.</param>
    /// <returns>True when the settings can be saved.</returns>
    private bool ValidateSettings(string address, string key, string fingerprint)
    {
        if (!SyncService.IsHttpsAddress(address) || (_canSync && key.Length < 16) || (key.Length is > 0 and < 16))
        {
            _status.Text = _canSync
                ? "Enter your PC's HTTPS address and a sync key of at least 16 characters."
                : "Enter your PC's HTTPS address and leave the key blank or enter at least 16 characters.";
            return false;
        }

        if (fingerprint.Length != 0 && (fingerprint.Length != 64 || !fingerprint.All(Uri.IsHexDigit)))
        {
            _status.Text = "Enter the PC certificate's 64-character SHA-256 fingerprint.";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Reports each transfer independently and distinguishes page cancellation from an HTTP timeout.
    /// </summary>
    /// <param name="section">The transfer name shown on the page.</param>
    /// <param name="token">The current page request lifetime.</param>
    /// <param name="sync">The transfer to perform.</param>
    /// <returns>The section name and its result.</returns>
    private static async Task<string> SyncSectionAsync(string section, CancellationToken token, Func<Task<string>> sync)
    {
        string result;
        try
        {
            result = await sync();
        }
        catch (OperationCanceledException error)
            when (token.IsCancellationRequested && error.InnerException is not TimeoutException)
        {
            result = "Stopped. Unconfirmed changes remain on this phone.";
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.Unauthorized)
        {
            result = "The PC rejected the sync key. Check the key above.";
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            result = "The PC doesn't have this sync endpoint. Check the web app version.";
        }
        catch (HttpRequestException exception) when (section == "Food" && exception.StatusCode == HttpStatusCode.Conflict)
        {
            result = "A serving needs a matching food. Review the food name and nutrition on the phone and PC before retrying.";
        }
        catch (DataStoreException exception) when (section == "Food")
        {
            result = exception.Message;
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
        {
            result = "Couldn't connect over HTTPS. Check the address, certificate fingerprint, and PC network.";
        }
        catch (Exception)
        {
            result = "Sync couldn't finish. Pending changes are still saved.";
        }

        return $"{section}: {result}";
    }
}
