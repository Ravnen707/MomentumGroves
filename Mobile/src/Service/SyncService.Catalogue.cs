using System.Net.Http.Json;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.DTO.Nutrition;

namespace MomentumGroves.Mobile.Service;

public partial class SyncService
{
    private const string CatalogueCredential = "pc_catalogue_credential";

    /// <summary>Scopes the optional catalogue credential to the reviewed PC address and certificate.</summary>
    /// <param name="address">The configured HTTPS origin.</param>
    /// <param name="fingerprint">The certificate pin, when configured.</param>
    /// <param name="key">The PC's sync key or an empty string to disable access.</param>
    /// <returns>The secure storage operation.</returns>
    public async Task SaveCatalogueKeyAsync(string address, string fingerprint, string key)
    {
        if (key.Length == 0)
        {
            SecureStorage.Default.Remove(CatalogueCredential);
            return;
        }
        await SecureStorage.Default.SetAsync(CatalogueCredential, $"{address}\n{fingerprint}\n{key}");
    }

    /// <summary>Reads the optional key only for its configured destination.</summary>
    /// <returns>The matching key or an empty string.</returns>
    public async Task<string> CatalogueKeyAsync()
    {
        var stored = await SecureStorage.Default.GetAsync(CatalogueCredential);
        var parts = stored?.Split('\n', 3);
        return parts is { Length: 3 } && parts[0] == Address && parts[1] == CertificateFingerprint ? parts[2] : "";
    }

    /// <summary>Queries the explicitly selected Web catalogue without sending private library searches.</summary>
    /// <param name="query">The trimmed catalogue query.</param>
    /// <param name="drinks">Selects the Web Open Food Facts integration instead of Frida.</param>
    /// <param name="token">Cancels obsolete searches.</param>
    /// <returns>Catalogue items in Web result order.</returns>
    /// <exception cref="DataStoreException">The PC connection is unavailable or unauthorized.</exception>
    public async Task<List<CatalogueProduct>> SearchCatalogueAsync(string query, bool drinks, CancellationToken token)
    {
        var address = Address;
        var fingerprint = CertificateFingerprint;
        var key = await CatalogueKeyAsync();
        token.ThrowIfCancellationRequested();
        if (!IsHttpsAddress(address) || key.Length < 16 || address != Address || fingerprint != CertificateFingerprint)
        {
            throw new DataStoreException("Configure the HTTPS address and catalogue sync key in PC Settings.");
        }
        using var client = CreateClient(new Uri(address), fingerprint, TimeSpan.FromSeconds(30));
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/mobile/foods/catalogue?drinks={drinks}")
        {
            Content = JsonContent.Create(query)
        };
        request.Headers.Add("X-Momentum-Sync-Key", key);
        using var response = await client.SendAsync(request, token);
        if (!response.IsSuccessStatusCode)
        {
            throw new DataStoreException("Catalogue unavailable. Check the PC version, connection and sync key.");
        }
        return await response.Content.ReadFromJsonAsync<List<CatalogueProduct>>(token) ?? [];
    }
}
