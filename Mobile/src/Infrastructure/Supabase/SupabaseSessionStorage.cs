using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Data;
using Supabase.Gotrue;
using Supabase.Gotrue.Interfaces;

namespace MomentumGroves.Mobile.Infrastructure.Supabase;

internal sealed class SupabaseSessionStorage(ISecureStorage storage, SupabaseConfiguration configuration)
    : IGotrueSessionPersistence<Session>
{
    private readonly string _key = "supabase.session." +
                                   Convert.ToHexString(SHA256.HashData(
                                       Encoding.UTF8.GetBytes(configuration.Url)));

    /// <summary>Requires asynchronous platform storage for credential writes.</summary>
    /// <param name="session">The issued session.</param>
    /// <exception cref="NotSupportedException">Synchronous writes are unsupported.</exception>
    public void SaveSession(Session session)
    {
        throw new NotSupportedException();
    }

    /// <summary>Requires asynchronous session removal.</summary>
    /// <exception cref="NotSupportedException">Synchronous removal is unsupported.</exception>
    public void DestroySession()
    {
        throw new NotSupportedException();
    }

    /// <summary>Requires asynchronous platform storage for credential reads.</summary>
    /// <returns>No synchronous result is available.</returns>
    /// <exception cref="NotSupportedException">Synchronous reads are unsupported.</exception>
    public Session? LoadSession()
    {
        throw new NotSupportedException();
    }

    /// <summary>Replaces the session under the original project key independently of the app version.</summary>
    /// <param name="session">The newly issued credentials and original issue time.</param>
    /// <param name="cancellationToken">Cancels before storage begins.</param>
    /// <returns>Completion of the secure write.</returns>
    /// <exception cref="DataStoreException">The phone could not persist the credentials.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled before the write.</exception>
    public async Task SaveSessionAsync(Session session, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await storage.SetAsync(_key, JsonSerializer.Serialize(session)).ConfigureAwait(false);
        }
        catch (Exception)
        {
            throw new DataStoreException("Could not save the Supabase session securely. Unlock the phone and retry.");
        }
    }

    /// <summary>Removes only this project's credentials, leaving encrypted offline work untouched.</summary>
    /// <param name="cancellationToken">Cancels before removal begins.</param>
    /// <returns>Completion of local removal.</returns>
    /// <exception cref="DataStoreException">The phone could not remove the session.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled before removal.</exception>
    public async Task DestroySessionAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            if (storage.Remove(_key) || await storage.GetAsync(_key).ConfigureAwait(false) == null)
            {
                return;
            }
        }
        catch (Exception)
        {
            throw new DataStoreException("Secure storage is unavailable. Unlock the phone and retry sign-out.");
        }

        throw new DataStoreException("The saved Supabase session could not be removed. Retry sign-out.");
    }

    /// <summary>Loads existing installations without treating a locked keystore as an empty session.</summary>
    /// <param name="cancellationToken">Cancels before reading.</param>
    /// <returns>The stored session or null for missing or corrupt JSON.</returns>
    /// <exception cref="DataStoreException">Secure storage is unavailable.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled before reading.</exception>
    public async Task<Session?> LoadSessionAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string? payload;
        try
        {
            payload = await storage.GetAsync(_key).ConfigureAwait(false);
        }
        catch (Exception)
        {
            throw new DataStoreException("Secure storage is unavailable. Unlock the phone and retry.");
        }

        if (payload == null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<Session>(payload);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
