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

/// <summary>Serializes access to one project's secure session and authorized Supabase requests.</summary>
public sealed partial class SupabaseSessionService
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly SupabaseConfiguration _configuration;
    private readonly IGotrueSessionPersistence<Session> _persistence;
    private readonly HttpClient _http;
    private readonly Api _auth;

    /// <summary>Uses the SDK authentication endpoints without starting a competing refresh timer.</summary>
    /// <param name="configuration">The validated project URL and publishable key.</param>
    /// <param name="persistence">The project's secure session storage.</param>
    /// <param name="http">The shared transport with redirects disabled.</param>
    public SupabaseSessionService(SupabaseConfiguration configuration, IGotrueSessionPersistence<Session> persistence,
        HttpClient http)
    {
        _configuration = configuration;
        _persistence = persistence;
        _http = http;
        _auth = new Api($"{configuration.Url}/auth/v1", new Dictionary<string, string> { ["apikey"] = configuration.Key }, http);
    }

    /// <summary>Resolves the authenticated user ID for a sequence of account-bound calls.</summary>
    /// <param name="token">Cancels waiting for the session.</param>
    /// <returns>The confirmed account identifier without exposing a credential.</returns>
    public Task<string> RequireAccountIdAsync(CancellationToken token)
    {
        return UseAsync(async () =>
        {
            var session = await RequireSessionAsync(null).ConfigureAwait(false);
            return session.User!.Id!;
        }, token);
    }

    /// <summary>Restores the project account and renews expired credentials when connected.</summary>
    /// <returns>The stored email or account identifier, including during an outage, or null when signed out.</returns>
    /// <exception cref="DataStoreException">Secure storage is unavailable or the session was revoked.</exception>
    public Task<string?> AccountAsync()
    {
        return UseAsync(async () =>
        {
            var session = await LoadAsync().ConfigureAwait(false);
            if (session != null && NeedsRefresh(session))
            {
                try
                {
                    session = await RefreshAsync(session).ConfigureAwait(false);
                }
                catch (NutritionConnectionException)
                {
                    // The owner remains known offline. No expired token is supplied to a request.
                }
            }

            return session?.User?.Email ?? session?.User?.Id;
        });
    }

    /// <summary>Publishes a new account only after secure storage accepts its complete session.</summary>
    /// <param name="email">The account email.</param>
    /// <param name="password">The password used only for this sign-in request.</param>
    /// <returns>Completion of authentication and persistence.</returns>
    /// <exception cref="DataStoreException">Authentication or secure persistence failed.</exception>
    public Task SignInAsync(string email, string password)
    {
        return UseAsync(async () =>
        {
            var session = await _auth.SignInWithEmail(email.Trim(), password).ConfigureAwait(false);
            if (session == null || !Complete(session) || NeedsRefresh(session, justIssued: true))
            {
                throw new DataStoreException("Supabase did not return a complete session.");
            }

            await _persistence.SaveSessionAsync(session).ConfigureAwait(false);
            _pendingRotation = null;
            return true;
        });
    }

    /// <summary>Removes the local session before attempting revocation on this device.</summary>
    /// <returns>Completion of local logout and remote revocation.</returns>
    /// <exception cref="DataStoreException">Local storage or remote revocation failed.</exception>
    public Task SignOutAsync()
    {
        return UseAsync(async () =>
        {
            Session? session;
            try
            {
                session = _pendingRotation ?? await _persistence.LoadSessionAsync().ConfigureAwait(false);
            }
            finally
            {
                _pendingRotation = null;
                await _persistence.DestroySessionAsync().ConfigureAwait(false);
            }

            if (session?.AccessToken is { Length: > 0 } access)
            {
                await RevokeAsync(access).ConfigureAwait(false);
            }

            return true;
        });
    }

    /// <summary>Revokes the captured device session without affecting other devices.</summary>
    /// <param name="access">The previous session's access token.</param>
    /// <returns>The Supabase logout request.</returns>
    /// <exception cref="DataStoreException">Remote logout could not be confirmed.</exception>
    private async Task RevokeAsync(string access)
    {
        try
        {
            await _auth.SignOut(access, SignOutScope.Local).ConfigureAwait(false);
        }
        catch (Exception error) when (error is GotrueException or HttpRequestException or OperationCanceledException)
        {
            throw new DataStoreException("Signed out on this phone. Supabase could not revoke the remote session.");
        }
    }

    /// <summary>Supplies a current credential and its owner for account-scoped operations.</summary>
    /// <param name="token">Cancels waiting for the session.</param>
    /// <returns>The verified session owner and access token.</returns>
    /// <exception cref="DataStoreException">The session is missing or cannot be renewed.</exception>
    /// <exception cref="OperationCanceledException">The requesting operation was cancelled.</exception>
    public Task<(string Account, string Token)> GetImageSessionAsync(CancellationToken token = default)
    {
        return UseAsync(async () =>
        {
            var session = await RequireSessionAsync(null).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return (session.User!.Id!, session.AccessToken!);
        }, token);
    }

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

    /// <summary>Reports a successful transport response by RPC name only, after releasing the session gate.</summary>
    public event Action<string>? RpcCompleted;

    /// <summary>Checks session ownership and signals successful RPC responses outside the session gate.</summary>
    /// <param name="name">Exposed function name.</param>
    /// <param name="parameters">Named function arguments.</param>
    /// <param name="token">Cancels obsolete requests.</param>
    /// <param name="expectedAccount">Owner of queued work, if applicable.</param>
    /// <param name="nutrition">Whether connectivity failures can defer synchronization.</param>
    /// <returns>The response body for validation by the caller.</returns>
    /// <exception cref="DataStoreException">The session is missing or belongs to a different account.</exception>
    /// <exception cref="NutritionConnectionException">The nutrition operation must be retried.</exception>
    /// <exception cref="OperationCanceledException">The request was cancelled.</exception>
    private async Task<string> RequestAsync(string name, object parameters, CancellationToken token, string? expectedAccount,
        bool nutrition)
    {
        var response = await UseAsync(async () =>
        {
            var session = await RequireSessionAsync(expectedAccount).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return await SendRpcAsync(session, name, parameters, token).ConfigureAwait(false);
        }, token, classifyNutritionTransport: nutrition).ConfigureAwait(false);
        RpcCompleted?.Invoke(name);
        return response;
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
    /// <exception cref="NutritionConnectionException">Renewal could not be confirmed.</exception>
    /// <exception cref="HttpRequestException">The server or transport rejected the request.</exception>
    /// <exception cref="OperationCanceledException">The request was cancelled.</exception>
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

        using var response = await PostRpcAsync(session, name, parameters, token).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized &&
            await ExpiredAccessAsync(response, token).ConfigureAwait(false))
        {
            token.ThrowIfCancellationRequested();
            var renewed = await RefreshAsync(session).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            using var retry = await PostRpcAsync(renewed, name, parameters, token).ConfigureAwait(false);
            return await ReadRpcAsync(retry, name, token).ConfigureAwait(false);
        }

        return await ReadRpcAsync(response, name, token).ConfigureAwait(false);
    }

    /// <summary>Dispatches the original RPC arguments with the active project and bearer token.</summary>
    /// <param name="session">The account-checked credentials.</param>
    /// <param name="name">The validated function name.</param>
    /// <param name="parameters">The original unrounded arguments.</param>
    /// <param name="token">Cancels the HTTP request.</param>
    /// <returns>The buffered response owned by the caller.</returns>
    /// <exception cref="OperationCanceledException">The caller cancelled the request or the transport timed out.</exception>
    /// <exception cref="HttpRequestException">The transport failed.</exception>
    private async Task<HttpResponseMessage> PostRpcAsync(Session session, string name, object parameters, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{_configuration.Url}/rest/v1/rpc/{name}");
        request.Headers.Add("apikey", _configuration.Key);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        request.Headers.Add("Content-Profile", "momentum_groves");
        request.Content = JsonContent.Create(parameters, options: SupabaseJson.Options);
        return await _http.SendAsync(request, token).ConfigureAwait(false);
    }

    /// <summary>Allows one retry only for a rejected JWT that expired before function execution.</summary>
    /// <param name="response">The unauthorized PostgREST response.</param>
    /// <param name="token">Cancels reading the diagnostic.</param>
    /// <returns>Whether PostgREST explicitly reported access token expiry.</returns>
    /// <exception cref="OperationCanceledException">The caller cancelled the diagnostic read.</exception>
    private static async Task<bool> ExpiredAccessAsync(HttpResponseMessage response, CancellationToken token)
    {
        try
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object && root.TryGetProperty("code", out var code) &&
                   code.ToString() is ("PGRST301" or "PGRST303") && root.TryGetProperty("message", out var message) &&
                   message.ToString().Contains("expired", StringComparison.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Validates an RPC response without replaying ambiguous writes or permission failures.</summary>
    /// <param name="response">The final provider response.</param>
    /// <param name="name">The requested function.</param>
    /// <param name="token">Cancels obsolete reads.</param>
    /// <returns>The confirmed response body.</returns>
    /// <exception cref="OperationCanceledException">The caller cancelled the response read.</exception>
    /// <exception cref="DataStoreException">A library operation was rejected.</exception>
    /// <exception cref="HttpRequestException">The provider returned an unsuccessful status.</exception>
    private static async Task<string> ReadRpcAsync(HttpResponseMessage response, string name, CancellationToken token)
    {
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
    /// Serializes sign-in, restoration, rotation and dispatch under one session gate.
    /// </summary>
    /// <param name="action">The operation holding exclusive access to session changes.</param>
    /// <param name="token">Cancels waiting or prevents dispatch.</param>
    /// <param name="classifyNutritionTransport">Whether transport failures should defer nutrition replay.</param>
    /// <returns>The operation result.</returns>
    /// <typeparam name="TResult">The operation result type.</typeparam>
    /// <exception cref="OperationCanceledException">The caller cancelled while waiting or dispatching.</exception>
    /// <exception cref="DataStoreException">Authentication, storage or dispatch failed.</exception>
    /// <exception cref="NutritionConnectionException">A retryable nutrition request lost connectivity.</exception>
    private async Task<TResult> UseAsync<TResult>(Func<Task<TResult>> action,
        CancellationToken token = default, bool classifyNutritionTransport = false)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested();
            return await action().ConfigureAwait(false);
        }
        catch (Exception error) when (error is GotrueException or HttpRequestException or
                                      OperationCanceledException or NutritionConnectionException)
        {
            token.ThrowIfCancellationRequested();
            throw RequestFailure(error, classifyNutritionTransport);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Separates rejected operations from temporary outages eligible for nutrition replay.</summary>
    /// <param name="error">The transport or authentication failure.</param>
    /// <param name="nutrition">Whether the operation supports deferred nutrition synchronization.</param>
    /// <returns>A safe failure suitable for the caller's retry policy.</returns>
    private static Exception RequestFailure(Exception error, bool nutrition)
    {
        if (error is GotrueException auth)
        {
            return AuthenticationFailure(auth);
        }

        if (error is HttpRequestException { StatusCode: { } status } && (!nutrition || (int)status < 500))
        {
            return new DataStoreException((int)status switch
            {
                401 => "Supabase rejected this session request. Retry or check the project settings.",
                403 => "This account cannot access Momentum Groves in Supabase.",
                _ => "Supabase could not complete the request. Check the configuration or try again."
            });
        }

        return nutrition ? new NutritionConnectionException() :
            new DataStoreException("Supabase is unreachable. Check your connection and try again.");
    }
}
