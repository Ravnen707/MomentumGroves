using System.Text.Json;
using MomentumGroves.Infrastructure.Serialization;
using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Data;
using Supabase.Gotrue;
using Supabase.Gotrue.Exceptions;
using Supabase.Gotrue.Interfaces;
using static Supabase.Gotrue.Constants;
using Supabase.Postgrest.Exceptions;

namespace MomentumGroves.Mobile.Service.Supabase;

public sealed class SupabaseSessionService(
    SupabaseConfiguration configuration, IGotrueSessionPersistence<Session> persistence, HttpClient http)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private global::Supabase.Client? _client;

    public Task<string?> AccountAsync() => UseAsync(client =>
        Task.FromResult(client.Auth.CurrentSession?.User?.Email));

    public Task SignInAsync(string email, string password) =>
        UseAsync(async client =>
        {
            if (await client.Auth.SignIn(email.Trim(), password) is null)
                throw new DataStoreException("Supabase did not return a session.");
            return true;
        });

    public async Task SignOutAsync()
    {
        await _gate.WaitAsync();
        try
        {
            try
            {
                if (_client?.Auth.CurrentSession is not null)
                    await _client.Auth.SignOut(SignOutScope.Local);
            }
            catch (Exception exception) when (exception is GotrueException or HttpRequestException or OperationCanceledException)
            {
                throw new DataStoreException("Signed out on this phone. Supabase could not revoke the remote session.");
            }
            finally
            {
                _client?.Auth.StopAutoRefresh();
                _client = null;
                await persistence.DestroySessionAsync();
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<(string Account, string Token)> GetImageSessionAsync(CancellationToken token = default) =>
        UseAsync(client => client.Auth.CurrentSession is { User.Id: { } account, AccessToken: { } accessToken }
            ? Task.FromResult((account, accessToken))
            : throw new DataStoreException("Sign in to Supabase in Settings."), token);

    /// <summary>Calls a Supabase function using the current authenticated session.</summary>
    /// <typeparam name="TResponse">The expected response type.</typeparam>
    /// <param name="name">The exposed function name.</param>
    /// <param name="parameters">The named function arguments.</param>
    /// <param name="token">Cancels queued requests and rejects obsolete responses.</param>
    /// <returns>The decoded function response.</returns>
    /// <exception cref="DataStoreException">The session is missing or the function returned no data.</exception>
    public Task<TResponse> RpcAsync<TResponse>(string name, object parameters, CancellationToken token = default)
        where TResponse : class
    {
        return UseAsync(async client =>
        {
            if (client.Auth.CurrentSession is null)
            {
                throw new DataStoreException("Sign in to Supabase in Settings.");
            }

            var result = await client.Rpc<TResponse>(name, parameters).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return result ?? throw new DataStoreException("Supabase returned an empty response.");
        }, token);
    }

    /// <summary>
    /// Calls an authenticated RPC and returns its JSON without discarding unknown document properties.
    /// </summary>
    /// <param name="name">The exposed RPC name.</param>
    /// <param name="parameters">The named JSON arguments.</param>
    /// <param name="token">Cancels queued reads and rejects obsolete responses.</param>
    /// <param name="expectedAccount">The account that owns durable queued data, when replaying.</param>
    /// <returns>The response JSON.</returns>
    public Task<string> RpcJsonAsync(string name, object parameters, CancellationToken token = default, string? expectedAccount = null)
    {
        return UseAsync(async client =>
        {
            if (client.Auth.CurrentSession is null)
            {
                throw new DataStoreException("Sign in to Supabase in Settings.");
            }

            if (expectedAccount is not null && client.Auth.CurrentSession.User?.Id != expectedAccount)
            {
                throw new DataStoreException("The selected Supabase account changed before synchronization.");
            }

            var response = await client.Rpc(name, parameters).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return response.Content ?? throw new DataStoreException("Supabase returned an empty response.");
        }, token, classifyNutritionTransport: true);
    }

    /// <summary>
    /// Checks the application status independently from the HTTP status.
    /// </summary>
    /// <typeparam name="TResponse">The successful response shape.</typeparam>
    /// <param name="name">The exposed RPC name.</param>
    /// <param name="arguments">The named RPC arguments.</param>
    /// <param name="expected">The required success status.</param>
    /// <param name="token">Cancels obsolete reads.</param>
    /// <param name="account">The original account for queued or cached operations.</param>
    /// <returns>The validated response.</returns>
    /// <exception cref="NutritionConflictException">The server reported a conflicting change.</exception>
    /// <exception cref="DataStoreException">The response status or data was unexpected.</exception>
    public async Task<TResponse> CallNutritionAsync<TResponse>(string name, object arguments, string expected,
        CancellationToken token, string? account = null) where TResponse : class
    {
        var json = await RpcJsonAsync(name, arguments, token, account).ConfigureAwait(false);
        using var document = JsonDocument.Parse(json);
        var status = document.RootElement.GetProperty("status").GetString();
        if (status == "conflict")
        {
            throw new NutritionConflictException();
        }
        if (status != expected)
        {
            throw new DataStoreException(status == "invalid" ? "Supabase rejected these values. Review the form." :
                "Supabase returned an unexpected nutrition response.");
        }
        return document.RootElement.Deserialize<TResponse>(SupabaseJson.Options)
            ?? throw new DataStoreException("Supabase returned no nutrition data.");
    }

    /// <summary>
    /// Runs one request while holding the shared authenticated client gate.
    /// </summary>
    /// <param name="action">The operation using the initialized client.</param>
    /// <param name="token">Cancels waiting or prevents dispatch.</param>
    /// <param name="classifyNutritionTransport">Whether transport failures should defer nutrition replay.</param>
    /// <returns>The operation result.</returns>
    /// <typeparam name="TResult">The operation result type.</typeparam>
    private async Task<TResult> UseAsync<TResult>(Func<global::Supabase.Client, Task<TResult>> action,
        CancellationToken token = default, bool classifyNutritionTransport = false)
    {
        // The SDK exposes one mutable authenticated client and no per-RPC cancellation.
        // Leave the gate held until an in-flight call finishes, even if its reader leaves.
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            _client ??= await InitializeClientAsync().ConfigureAwait(false);

            token.ThrowIfCancellationRequested();
            return await action(_client).ConfigureAwait(false);
        }
        catch (GotrueException exception)
        {
            throw await AuthenticationFailureAsync(exception).ConfigureAwait(false);
        }
        catch (PostgrestException exception) when (classifyNutritionTransport && (exception.StatusCode == 0 || exception.StatusCode >= 500))
        {
            throw new NutritionConnectionException();
        }
        catch (PostgrestException exception)
        {
            throw new DataStoreException(exception.StatusCode switch
            {
                401 => "Supabase requires a valid session. Review your sign-in in Settings.",
                403 => "This account cannot access Momentum Groves in Supabase.",
                _ => "Supabase could not complete the request. Check the configuration or try again."
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (classifyNutritionTransport && exception is (HttpRequestException or OperationCanceledException))
        {
            throw new NutritionConnectionException();
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
        {
            throw new DataStoreException("Supabase is unreachable. Check your connection and try again.");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Initializes the account client under the session gate before publishing it.
    /// </summary>
    /// <returns>The initialized Supabase client.</returns>
    private async Task<global::Supabase.Client> InitializeClientAsync()
    {
        var client = new global::Supabase.Client(configuration.Url, configuration.Key,
            new global::Supabase.SupabaseOptions
        {
            Schema = "momentum_groves",
            HttpClient = http,
            SessionHandler = persistence,
            AutoRefreshToken = true,
            AutoConnectRealtime = false
        });
        await client.InitializeAsync().ConfigureAwait(false);
        return client;
    }

    /// <summary>
    /// Clears expired sessions and translates authentication failures into safe messages.
    /// </summary>
    /// <param name="exception">The SDK authentication failure.</param>
    /// <returns>The error to present to the caller.</returns>
    private async Task<DataStoreException> AuthenticationFailureAsync(GotrueException exception)
    {
        if (exception.ErrorCode is "refresh_token_not_found" or "refresh_token_already_used" or "session_not_found")
        {
            _client?.Auth.StopAutoRefresh();
            _client = null;
            await persistence.DestroySessionAsync();
            return new DataStoreException("Your Supabase session expired. Sign in again.");
        }

        return new DataStoreException(exception.StatusCode is 400 or 401 or 403
            ? "Supabase rejected the sign-in. Check your account details."
            : "Supabase authentication is unavailable. Try again.");
    }
}
