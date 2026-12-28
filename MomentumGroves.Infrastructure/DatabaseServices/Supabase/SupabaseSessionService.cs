using System.Text.Json;
using MomentumGroves.Infrastructure.Serialization;
using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Data;
using Supabase.Gotrue;
using Supabase.Gotrue.Exceptions;
using Supabase.Gotrue.Interfaces;
using static Supabase.Gotrue.Constants;
using System.Net.Http.Headers;
using System.Net.Http.Json;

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
    public async Task<TResponse> RpcAsync<TResponse>(string name, object parameters, CancellationToken token = default)
        where TResponse : class
    {
        var json = await RequestAsync(name, parameters, token, null, false).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new DataStoreException("Supabase returned an empty response.");
        }

        return JsonSerializer.Deserialize<TResponse>(json, SupabaseJson.Options)
            ?? throw new DataStoreException("Supabase returned an empty response.");
    }

    /// <summary>
    /// Calls an authenticated RPC and returns its JSON without discarding unknown document properties.
    /// </summary>
    /// <param name="name">The exposed RPC name.</param>
    /// <param name="parameters">The named JSON arguments.</param>
    /// <param name="token">Cancels queued reads and rejects obsolete responses.</param>
    /// <param name="expectedAccount">The account that owns durable queued data, when replaying.</param>
    /// <returns>The response JSON.</returns>
    public async Task<string> RpcJsonAsync(string name, object parameters, CancellationToken token = default, string? expectedAccount = null)
    {
        var json = await RequestAsync(name, parameters, token, expectedAccount, true).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(json) ? throw new DataStoreException("Supabase returned an empty response.") : json;
    }

    /// <summary>Checks session ownership inside the gate before dispatching a typed or raw RPC.</summary>
    /// <param name="name">Exposed function name.</param>
    /// <param name="parameters">Named function arguments.</param>
    /// <param name="token">Cancels obsolete requests.</param>
    /// <param name="expectedAccount">Owner of queued work, if applicable.</param>
    /// <param name="nutrition">Whether connectivity failures can defer synchronization.</param>
    /// <returns>The response body for validation by the caller.</returns>
    /// <exception cref="DataStoreException">The session is missing or belongs to a different account.</exception>
    private Task<string> RequestAsync(string name, object parameters, CancellationToken token, string? expectedAccount, bool nutrition)
    {
        return UseAsync(async client =>
        {
            if (client.Auth.CurrentSession is not { } session)
            {
                throw new DataStoreException("Sign in to Supabase in Settings.");
            }

            if (expectedAccount is not null && session.User?.Id != expectedAccount)
            {
                throw new DataStoreException("The selected Supabase account changed before synchronization.");
            }

            return await SendRpcAsync(session, name, parameters, token).ConfigureAwait(false);
        }, token, classifyNutritionTransport: nutrition);
    }

    /// <summary>
    /// Sends the original numeric arguments under the authenticated session gate. Postgrest 8.14 reparses
    /// integer arguments as doubles, which can select a different row for large database identifiers.
    /// </summary>
    /// <param name="session">The session checked for the current operation.</param>
    /// <param name="name">Exposed function name.</param>
    /// <param name="parameters">Named function arguments.</param>
    /// <param name="token">Cancels obsolete reads.</param>
    /// <returns>The confirmed JSON response.</returns>
    /// <exception cref="DataStoreException">The session or function name is invalid, or the server rejected a serving or library write.</exception>
    /// <exception cref="HttpRequestException">The server or transport rejected the request.</exception>
    private async Task<string> SendRpcAsync(Session session, string name, object parameters, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(session.AccessToken))
        {
            throw new DataStoreException("Sign in to Supabase in Settings.");
        }

        if (string.IsNullOrEmpty(name) || name.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_'))
        {
            throw new DataStoreException("Invalid Supabase function name.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{configuration.Url}/rest/v1/rpc/{name}");
        request.Headers.Add("apikey", configuration.Key);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        request.Headers.Add("Content-Profile", "momentum_groves");
        request.Content = JsonContent.Create(parameters, options: SupabaseJson.Options);
        using var response = await http.SendAsync(request, token).ConfigureAwait(false);
        var status = (int)response.StatusCode;
        if (name is ("mobile_create_serving" or "mobile_manage_library") && status is (300 or >= 400 and < 500 and not 401 and not 403))
        {
            var body = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            throw new DataStoreException(LibraryFailure(name, status, body));
        }

        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return json;
    }

    /// <summary>Identifies rejected library writes without exposing provider messages, request values or database details.</summary>
    /// <param name="name">The requested library function.</param>
    /// <param name="status">HTTP rejection status.</param>
    /// <param name="body">The untrusted response, which may be a non-JSON gateway error.</param>
    /// <returns>A safe diagnostic suitable for the Mobile form.</returns>
    private static string LibraryFailure(string name, int status, string body)
    {
        var operation = name == "mobile_create_serving" ? "Create Serving" : "Library change";
        string? code = null;
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("code", out var value) && value.ValueKind == JsonValueKind.String)
            {
                code = value.GetString();
            }
        }
        catch (JsonException)
        {
            return $"{operation} failed (HTTP {status}). Supabase returned an unreadable error.";
        }

        return code switch
        {
            "PGRST202" => $"{operation} failed (PGRST202). Supabase cannot find {name} with the required parameters. Check the migration and schema cache.",
            "PGRST203" => $"{operation} failed (PGRST203). Supabase found conflicting versions of {name}.",
            "23505" => $"{operation} failed (23505). A unique value is already in use. Refresh the library before retrying.",
            "23503" => $"{operation} failed (23503). Check the linked food or recipe and refresh the library.",
            "23514" or "23502" or "22P02" or "22003" => $"{operation} failed ({code}). Check the source and entered values.",
            "42702" or "42703" or "42883" or "42P01" or "PGRST204" => $"{operation} failed ({code}). Check the Supabase schema for {name}.",
            _ => $"{operation} failed (HTTP {status}). Supabase rejected the request to {name}."
        };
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
    /// <exception cref="NutritionConnectionException">No confirmation was received.</exception>
    /// <exception cref="NutritionConflictException">The server reported a conflicting change.</exception>
    /// <exception cref="DataStoreException">The response status or data was unexpected.</exception>
    public async Task<TResponse> CallNutritionAsync<TResponse>(string name, object arguments, string expected,
        CancellationToken token, string? account = null) where TResponse : class
    {
        var json = await RequestAsync(name, arguments, token, account, true).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new NutritionConnectionException();
        }

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("status", out var outcome) || outcome.ValueKind != JsonValueKind.String)
        {
            throw new NutritionConnectionException();
        }

        var status = outcome.GetString();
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
        // The SDK exposes one mutable authenticated client.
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
        catch (HttpRequestException exception) when (classifyNutritionTransport && (int?)exception.StatusCode >= 500)
        {
            throw new NutritionConnectionException();
        }
        catch (HttpRequestException exception) when (exception.StatusCode.HasValue)
        {
            throw new DataStoreException((int)exception.StatusCode.Value switch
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
