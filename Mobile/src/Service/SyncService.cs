using System.Net.Http.Json;
using System.Net.Security;
using System.Security.Cryptography;
using MomentumGroves.Infrastructure.Serialization;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Data.Local;
using FoodSyncDto = MomentumGroves.Models.FoodSyncDto;

namespace MomentumGroves.Mobile.Service;

/// <summary>Transfers pending foods and removes only desktop-acknowledged local entries.</summary>
public sealed class SyncService
{
    private readonly LocalFoodStore _storage;
    private const string AddressKey = "pc_sync_address";
    private const string SecretKey = "pc_sync_secret";
    private const string FingerprintKey = "pc_sync_certificate";

    private readonly IPreferences _preferences;
    private readonly ISecureStorage _secrets;
    private readonly Func<Uri, string, TimeSpan, HttpClient> _createClient;

    /// <summary>Uses the device settings and certificate-checked PC transport.</summary>
    /// <param name="storage">Pending foods owned by this device.</param>
    public SyncService(LocalFoodStore storage) : this(storage, Preferences.Default, SecureStorage.Default, CreateClient)
    {
    }

    /// <summary>Configures PC synchronization for one private device store.</summary>
    /// <param name="storage">Pending foods and attached servings.</param>
    /// <param name="preferences">PC address, certificate fingerprint and legacy settings.</param>
    /// <param name="secrets">Device-protected key storage.</param>
    /// <param name="createClient">Creates an origin-specific client for a single transfer.</param>
    public SyncService(LocalFoodStore storage, IPreferences preferences, ISecureStorage secrets,
        Func<Uri, string, TimeSpan, HttpClient> createClient)
    {
        _storage = storage;
        _preferences = preferences;
        _secrets = secrets;
        _createClient = createClient;
    }

    public string Address
    {
        get => _preferences.Get(AddressKey, "");
        set => _preferences.Set(AddressKey, value.Trim());
    }

    public string CertificateFingerprint
    {
        get => _preferences.Get(FingerprintKey, "");
        set => _preferences.Set(FingerprintKey, value);
    }

    public static string NormalizeFingerprint(string input) =>
        string.Concat(input.Where(character => !char.IsWhiteSpace(character) && character != ':'));

    /// <summary>Creates a transfer client using the current PC origin and trust settings.</summary>
    /// <param name="timeout">Maximum duration of each request.</param>
    /// <returns>A client owned by the caller.</returns>
    public HttpClient CreateClient(TimeSpan timeout)
    {
        return _createClient(new Uri(Address), CertificateFingerprint, timeout);
    }

    /// <summary>Creates a non-redirecting client for a specific PC endpoint.</summary>
    /// <param name="address">PC origin.</param>
    /// <param name="fingerprint">Expected certificate hash or empty for system trust.</param>
    /// <param name="timeout">Request timeout.</param>
    /// <returns>A client scoped to the supplied origin.</returns>
    internal static HttpClient CreateClient(Uri address, string fingerprint, TimeSpan timeout)
    {
        var handler = new HttpClientHandler { AllowAutoRedirect = false };
        if (fingerprint.Length > 0)
        {
            handler.ServerCertificateCustomValidationCallback = (request, certificate, _, errors) =>
                request.RequestUri is { } target && target.Scheme == Uri.UriSchemeHttps &&
                target.IdnHost == address.IdnHost && target.Port == address.Port &&
                certificate is not null && (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) == 0 &&
                DateTime.UtcNow >= certificate.NotBefore.ToUniversalTime() &&
                DateTime.UtcNow <= certificate.NotAfter.ToUniversalTime() &&
                string.Equals(certificate.GetCertHashString(HashAlgorithmName.SHA256), fingerprint,
                    StringComparison.OrdinalIgnoreCase);
        }

        return new HttpClient(handler) { Timeout = timeout, BaseAddress = address };
    }

    /// <summary>Reads the protected sync key and migrates a legacy preference on first access.</summary>
    /// <returns>The configured key, or an empty string when absent.</returns>
    public async Task<string> GetSecretAsync()
    {
        var secret = await _secrets.GetAsync(SecretKey);
        if (secret is not null)
        {
            return secret;
        }

        secret = _preferences.Get(SecretKey, "").Trim();
        if (secret.Length > 0)
        {
            await SaveSecretAsync(secret);
        }

        return secret;
    }

    /// <summary>Removes the legacy preference only after the protected key has been stored.</summary>
    /// <param name="secret">Key supplied through PC settings.</param>
    /// <returns>The completed secure write.</returns>
    public async Task SaveSecretAsync(string secret)
    {
        await _secrets.SetAsync(SecretKey, secret.Trim());
        _preferences.Remove(SecretKey);
    }

    public static bool IsHttpsAddress(string? address) =>
        Uri.TryCreate(address?.Trim(), UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps && uri.Host.Length > 0 && uri.UserInfo.Length == 0 &&
        uri.AbsolutePath == "/" && uri.Query.Length == 0 && uri.Fragment.Length == 0;

    /// <summary>
    /// Transfers pending foods to the PC and removes only fully acknowledged batches.
    /// </summary>
    /// <param name="token">Cancels the initial read and stops new batches before dispatch.</param>
    /// <returns>The total sent, imported and skipped food counts.</returns>
    public async Task<(int sent, int imported, int skipped)> TransferAsync(CancellationToken token = default)
    {
        var foods = await _storage.GetFoodsAsync(token);
        if (foods.Count == 0)
        {
            return (0, 0, 0);
        }

        var address = Address.Trim().TrimEnd('/');
        var secret = await GetSecretAsync();
        if (!IsHttpsAddress(address) || secret.Length < 16)
        {
            throw new InvalidOperationException(
                "Enter your PC's HTTPS address and a sync key of at least 16 characters.");
        }

        var imported = 0;
        var skipped = 0;
        using var client = CreateClient(TimeSpan.FromSeconds(60));
        foreach (var batch in foods.Chunk(100))
        {
            var payload = batch.Select(food => new FoodSyncDto
            {
                Id = food.Id, Name = food.Name, Unit = food.Unit, Kcal = food.Kcal,
                Protein = food.Protein, Carbs = food.Carbs, Fat = food.Fat, Fiber = food.Fiber, Servings = food.Servings
            }).ToList();
            using var request = new HttpRequestMessage(HttpMethod.Post, address + "/api/mobile/foods/import")
            {
                Content = FoodSyncJson.CreateContent(payload)
            };
            request.Headers.Add("X-Momentum-Sync-Key", secret);
            // Let a dispatched batch finish under the HTTP timeout so its acknowledgement can be applied.
            token.ThrowIfCancellationRequested();
            using var response = await client.SendAsync(request, CancellationToken.None);
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"The PC rejected the transfer (HTTP {(int)response.StatusCode}).", null, response.StatusCode);
            }

            var result = await response.Content.ReadFromJsonAsync<SyncResult>(CancellationToken.None);
            if (result?.AcknowledgedIds == null || result.AcknowledgedIds.Count != batch.Length ||
                !result.AcknowledgedIds.ToHashSet().SetEquals(batch.Select(food => food.Id)))
            {
                throw new InvalidOperationException(
                    "The PC didn't confirm every food in this batch. The batch is still saved on this phone.");
            }

            var servings = batch.SelectMany(food => food.Servings ?? []).Select(item => item.Id).ToHashSet();
            if ((result.AcknowledgedServingIds?.Count ?? 0) != servings.Count || !servings.SetEquals(result.AcknowledgedServingIds ?? []))
            {
                throw new DataStoreException("The PC did not confirm the servings. Update the PC and sync again.");
            }

            await _storage.AcknowledgeAsync(batch);

            imported += result.Imported;
            skipped += result.Skipped;
        }

        return (foods.Count, imported, skipped);
    }

    private sealed class SyncResult
    {
        public int Imported { get; set; }
        public int Skipped { get; set; }
        public List<Guid>? AcknowledgedIds { get; set; }
        public List<Guid>? AcknowledgedServingIds { get; set; }
    }
}
