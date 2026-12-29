using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Infrastructure.Supabase;

namespace MomentumGroves.Mobile.Service.Supabase;

internal sealed class NutritionOfflineStorage
{
    private readonly SupabaseSessionStorage _session;
    private readonly ISecureStorage _secureStorage;
    private readonly IFileSystem _files;
    private readonly string _project;
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    /// Configures encrypted app-private nutrition files scoped to the Supabase project and account.
    /// </summary>
    /// <param name="session">The existing durable session storage.</param>
    /// <param name="secureStorage">The platform key store.</param>
    /// <param name="configuration">The active cloud project.</param>
    /// <param name="files">App-private storage locations, defaulting to the current device.</param>
    public NutritionOfflineStorage(SupabaseSessionStorage session, ISecureStorage secureStorage,
        SupabaseConfiguration configuration, IFileSystem? files = null)
    {
        _session = session;
        _secureStorage = secureStorage;
        _project = configuration.Url;
        _files = files ?? FileSystem.Current;
    }

    /// <summary>
    /// Identifies the persisted signed-in account without making a network request.
    /// </summary>
    /// <returns>The account ID, or null when signed out.</returns>
    public async Task<string?> AccountAsync()
    {
        return (await _session.LoadSessionAsync().ConfigureAwait(false))?.User?.Id;
    }

    /// <summary>
    /// Reads an encrypted queue or confirmed snapshot for the supplied account.
    /// </summary>
    /// <typeparam name="T">The stored document type.</typeparam>
    /// <param name="account">The original Supabase account.</param>
    /// <param name="name">The internal document name.</param>
    /// <param name="token">Cancels obsolete reads.</param>
    /// <returns>The decoded document, or null if absent.</returns>
    public async Task<T?> ReadAsync<T>(string account, string name, CancellationToken token = default) where T : class
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var scope = Scope(account);
            var path = Path.Combine(Root(name), scope, name);
            if (!File.Exists(path))
            {
                return null;
            }

            var key = await _secureStorage.GetAsync($"nutrition-cache.{scope}").ConfigureAwait(false);
            if (string.IsNullOrEmpty(key))
            {
                throw new CryptographicException("The on-device nutrition encryption key is unavailable.");
            }

            var packed = await File.ReadAllBytesAsync(path, token).ConfigureAwait(false);
            if (packed.Length < 28)
            {
                throw new CryptographicException("The on-device nutrition document is incomplete.");
            }

            var plaintext = new byte[packed.Length - 28];
            try
            {
                using var encryption = new AesGcm(Convert.FromBase64String(key), 16);
                encryption.Decrypt(packed.AsSpan(0, 12), packed.AsSpan(28), packed.AsSpan(12, 16), plaintext,
                    Encoding.UTF8.GetBytes($"{scope}/{name}"));
                return JsonSerializer.Deserialize<T>(plaintext, SupabaseNutritionStore.Json);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Atomically replaces an encrypted nutrition document after writing it in full.
    /// </summary>
    /// <typeparam name="T">The document type.</typeparam>
    /// <param name="account">The original Supabase account.</param>
    /// <param name="name">The internal document name.</param>
    /// <param name="value">The document to persist.</param>
    /// <returns>The durable write task.</returns>
    public async Task WriteAsync<T>(string account, string name, T value) where T : class
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var scope = Scope(account);
            var keyId = $"nutrition-cache.{scope}";
            var key = await _secureStorage.GetAsync(keyId).ConfigureAwait(false);
            if (string.IsNullOrEmpty(key))
            {
                key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
                await _secureStorage.SetAsync(keyId, key).ConfigureAwait(false);
            }

            var plaintext = JsonSerializer.SerializeToUtf8Bytes(value, SupabaseNutritionStore.Json);
            var packed = new byte[28 + plaintext.Length];
            try
            {
                RandomNumberGenerator.Fill(packed.AsSpan(0, 12));
                using var encryption = new AesGcm(Convert.FromBase64String(key), 16);
                encryption.Encrypt(packed.AsSpan(0, 12), plaintext, packed.AsSpan(28), packed.AsSpan(12, 16),
                    Encoding.UTF8.GetBytes($"{scope}/{name}"));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }

            var directory = Path.Combine(Root(name), scope);
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, name);
            var temporary = path + ".tmp";
            await File.WriteAllBytesAsync(temporary, packed).ConfigureAwait(false);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Keeps the durable journal and dated snapshots separate from purgeable library responses.
    /// </summary>
    /// <param name="name">The internal document name.</param>
    /// <returns>The root for the selected document type.</returns>
    private string Root(string name)
    {
        return name.StartsWith("mobile_", StringComparison.Ordinal) || name == "pending.json"
            ? Path.Combine(_files.AppDataDirectory, "nutrition-sync")
            : Path.Combine(_files.CacheDirectory, "nutrition-library");
    }

    /// <summary>
    /// Derives a path-safe identifier from a project and account.
    /// </summary>
    /// <param name="account">The authenticated account ID.</param>
    /// <returns>The project-account scope identifier.</returns>
    private string Scope(string account)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{_project}\n{account}")));
    }
}
