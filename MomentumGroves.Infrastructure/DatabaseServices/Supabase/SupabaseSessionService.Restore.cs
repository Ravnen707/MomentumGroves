using System.Buffers.Text;
using System.Text.Json;
using MomentumGroves.Mobile.Data;
using Supabase.Gotrue;
using Supabase.Gotrue.Exceptions;

namespace MomentumGroves.Mobile.Service.Supabase;

public partial class SupabaseSessionService
{
    private static readonly TimeSpan RefreshMargin = TimeSpan.FromSeconds(30);
    private Session? _pendingRotation;

    /// <summary>Reads the existing project key and retries a rotated credential write before reuse.</summary>
    /// <returns>The stored session or null if no recoverable identity remains.</returns>
    /// <exception cref="DataStoreException">Secure storage is temporarily unavailable.</exception>
    private async Task<Session?> LoadAsync()
    {
        var stored = await _persistence.LoadSessionAsync().ConfigureAwait(false);
        if (_pendingRotation is { } pending && pending.User?.Id == stored?.User?.Id)
        {
            await _persistence.SaveSessionAsync(pending).ConfigureAwait(false);
            stored = pending;
        }

        _pendingRotation = null;
        if (stored == null || (!string.IsNullOrWhiteSpace(stored.User?.Id) &&
                               !string.IsNullOrWhiteSpace(stored.RefreshToken)))
        {
            return stored;
        }

        await _persistence.DestroySessionAsync().ConfigureAwait(false);
        return null;
    }

    /// <summary>Requires an account identity and both credentials before accepting a session.</summary>
    /// <param name="session">The stored or newly issued credentials.</param>
    /// <returns>Whether the session can be used and renewed.</returns>
    private static bool Complete(Session session)
    {
        return !string.IsNullOrWhiteSpace(session.User?.Id) &&
               !string.IsNullOrWhiteSpace(session.AccessToken) &&
               !string.IsNullOrWhiteSpace(session.RefreshToken);
    }

    /// <summary>Checks queued data ownership before making any network request.</summary>
    /// <param name="expectedAccount">The original owner when dispatching account-bound work.</param>
    /// <returns>A current session for the original account.</returns>
    /// <exception cref="DataStoreException">Credentials are unavailable or the account changed.</exception>
    /// <exception cref="NutritionConnectionException">Renewal must be retried later.</exception>
    private async Task<Session> RequireSessionAsync(string? expectedAccount)
    {
        var session = await LoadAsync().ConfigureAwait(false)
                      ?? throw new DataStoreException("Sign in to Supabase in Settings.");
        if (expectedAccount != null && session.User!.Id != expectedAccount)
        {
            throw new DataStoreException("The selected Supabase account changed before synchronization.");
        }

        return NeedsRefresh(session) ? await RefreshAsync(session).ConfigureAwait(false) : session;
    }

    /// <summary>Uses the earlier expiry hint to schedule renewal. Supabase authorizes every request.</summary>
    /// <param name="session">The persisted credentials with their original issue time.</param>
    /// <param name="justIssued">Whether to check the actual expiry of a newly rotated token.</param>
    /// <returns>Whether the token is expired or approaching its renewal threshold.</returns>
    private static bool NeedsRefresh(Session session, bool justIssued = false)
    {
        var deadline = justIssued ? DateTimeOffset.UtcNow : DateTimeOffset.UtcNow.Add(RefreshMargin);
        if (string.IsNullOrWhiteSpace(session.AccessToken) ||
            session.ExpiresIn <= (deadline.UtcDateTime - session.CreatedAt.ToUniversalTime()).TotalSeconds)
        {
            return true;
        }

        var parts = session.AccessToken.Split('.');
        return parts.Length != 3 || !Base64Url.IsValid(parts[1]) ||
               ExpiredPayload(Base64Url.DecodeFromChars(parts[1]), deadline.ToUnixTimeSeconds());
    }

    /// <summary>Reads only the expiration hint. Never derives an account or permissions from token claims.</summary>
    /// <param name="payload">The decoded JWT payload.</param>
    /// <param name="deadline">The renewal threshold in Unix seconds.</param>
    /// <returns>Whether the expiration is missing, malformed or too close for dispatch.</returns>
    private static bool ExpiredPayload(byte[] payload, long deadline)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            return root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("exp", out var expiry) ||
                   expiry.ValueKind != JsonValueKind.Number || !expiry.TryGetInt64(out var seconds) || seconds <= deadline;
        }
        catch (JsonException)
        {
            return true;
        }
    }

    /// <summary>Completes single-use rotation inside the gate even when the requesting view closes.</summary>
    /// <param name="previous">The account and credentials being renewed.</param>
    /// <returns>The securely persisted replacement session.</returns>
    /// <exception cref="DataStoreException">The session was revoked, changed owner or could not be saved.</exception>
    /// <exception cref="NutritionConnectionException">The provider did not confirm a usable renewal.</exception>
    private async Task<Session> RefreshAsync(Session previous)
    {
        var next = await ExchangeAsync(previous).ConfigureAwait(false);
        if (next.User!.Id != previous.User!.Id)
        {
            throw new DataStoreException("The refreshed Supabase account does not match the saved account.");
        }

        if (NeedsRefresh(next, justIssued: true))
        {
            throw new NutritionConnectionException();
        }

        _pendingRotation = next;
        await _persistence.SaveSessionAsync(next).ConfigureAwait(false);
        _pendingRotation = null;
        return next;
    }

    /// <summary>Exchanges credentials without allowing an SDK callback to erase a recoverable session.</summary>
    /// <param name="session">The original project session.</param>
    /// <returns>A complete replacement from the authentication endpoint.</returns>
    /// <exception cref="DataStoreException">Supabase invalidated the session or denied access to the project.</exception>
    /// <exception cref="NutritionConnectionException">The exchange failed without confirming revocation.</exception>
    private async Task<Session> ExchangeAsync(Session session)
    {
        try
        {
            var next = await _auth.RefreshAccessToken(session.AccessToken ?? "", session.RefreshToken!).ConfigureAwait(false);
            if (next == null || !Complete(next))
            {
                throw new NutritionConnectionException();
            }

            return next;
        }
        catch (GotrueException error) when (InvalidSession(error))
        {
            await _persistence.DestroySessionAsync().ConfigureAwait(false);
            throw AuthenticationFailure(error);
        }
        catch (GotrueException error) when (error.StatusCode is 401 or 403)
        {
            throw new DataStoreException("Supabase denied session renewal. Check project access and retry.");
        }
        catch (Exception error) when (error is GotrueException or HttpRequestException or OperationCanceledException or JsonException)
        {
            throw new NutritionConnectionException();
        }
    }

    /// <summary>Limits automatic removal to explicit rejections from the refresh endpoint.</summary>
    /// <param name="error">The structured authentication failure.</param>
    /// <returns>Whether the server confirmed expiry or revocation.</returns>
    private static bool InvalidSession(GotrueException error)
    {
        return error.StatusCode is (400 or 401 or 403) && error.ErrorCode is
            ("refresh_token_not_found" or "refresh_token_already_used" or "session_not_found" or "session_expired");
    }

    /// <summary>Translates a provider rejection without exposing the response body or credentials.</summary>
    /// <param name="error">The authentication endpoint failure.</param>
    /// <returns>A safe account settings diagnostic.</returns>
    private static DataStoreException AuthenticationFailure(GotrueException error)
    {
        if (InvalidSession(error))
        {
            return new DataStoreException("Your Supabase session expired. Sign in again.");
        }

        return new DataStoreException(error.StatusCode is 400 or 401 or 403
            ? "Supabase rejected the sign-in. Check your account details."
            : "Supabase authentication is unavailable. Try again.");
    }
}
