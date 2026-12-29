using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Infrastructure.Supabase;
using MomentumGroves.Mobile.Service.Supabase;
using MomentumGroves.Mobile.Tests.Infrastructure;
using Supabase.Gotrue;

namespace MomentumGroves.Mobile.Tests.Data;

public partial class SupabaseProviderTests
{
    private static readonly string Rotated = SignedIn.Replace("fake-refresh", "rotated-fixture")
        .Replace(".signature", ".replacement");

    /// <summary>Creates the same secure record as an earlier installation without contacting a provider.</summary>
    /// <param name="storage">The isolated keystore shared across simulated launches.</param>
    /// <param name="expired">Whether the original issue time predates the access lifetime.</param>
    /// <returns>The project persistence adapter holding the fixture.</returns>
    private static async Task<SupabaseSessionStorage> SeedSessionAsync(MemorySecureStorage storage, bool expired = true)
    {
        var persistence = new SupabaseSessionStorage(storage, Config);
        var original = JsonSerializer.Deserialize<Session>(SignedIn)!;
        if (expired)
        {
            original.CreatedAt = DateTime.UtcNow.AddDays(-1);
        }

        var project = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Config.Url)));
        await storage.SetAsync($"supabase.session.{project}", JsonSerializer.Serialize(original));
        return persistence;
    }

    /// <summary>Verifies restoration after process replacement without password or redundant refresh requests.</summary>
    /// <returns>Completion of independent project, storage lock and restart checks.</returns>
    [Test]
    public async Task RestartRestoresOnlyTheSavedProjectAfterUnlock()
    {
        var storage = new MemorySecureStorage();
        await SeedSessionAsync(storage, false);
        using var http = new HttpClient(new ScriptedHttpHandler());
        var restored = new SupabaseSessionService(Config, new SupabaseSessionStorage(storage, Config), http);
        storage.Locked = true;
        Assert.ThrowsAsync<DataStoreException>(() => restored.AccountAsync());
        storage.Locked = false;
        Assert.That(await restored.AccountAsync(), Is.EqualTo("owner@example.invalid"));
        var other = SupabaseConfiguration.Parse("https://other.invalid", Config.Key);
        var isolated = new SupabaseSessionService(other, new SupabaseSessionStorage(storage, other), http);
        Assert.That(await isolated.AccountAsync(), Is.Null);
        Assert.That(storage.Count, Is.EqualTo(1));
    }

    /// <summary>Checks that concurrent consumers share a single renewal and the next launch sees the rotation.</summary>
    /// <returns>Completion of the original and reopened sessions.</returns>
    [Test]
    public async Task ExpiredSessionRotatesOnceAndSurvivesRestart()
    {
        var storage = new MemorySecureStorage();
        var persistence = await SeedSessionAsync(storage);
        var handler = new ScriptedHttpHandler(request =>
        {
            Assert.That(request.RequestUri!.PathAndQuery, Is.EqualTo("/auth/v1/token?grant_type=refresh_token"));
            Assert.That(request.Headers.GetValues("apikey").Single(), Is.EqualTo(Config.Key));
            return ScriptedHttpHandler.Json(Rotated);
        });
        using var http = new HttpClient(handler);
        var service = new SupabaseSessionService(Config, persistence, http);
        Assert.ThrowsAsync<DataStoreException>(() => service.RpcJsonAsync("mobile_foods", new { }, expectedAccount: "other"));
        var credentials = await Task.WhenAll(service.GetImageSessionAsync(), service.GetImageSessionAsync());
        Assert.That(credentials[0], Is.EqualTo(credentials[1]));
        Assert.That(credentials[0].Token, Does.EndWith(".replacement"));
        Assert.That((await persistence.LoadSessionAsync())!.RefreshToken, Is.EqualTo("rotated-fixture"));
        var reopened = new SupabaseSessionService(Config, new SupabaseSessionStorage(storage, Config), http);
        Assert.That(await reopened.GetImageSessionAsync(), Is.EqualTo(credentials[0]));
        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Proves an outage leaves credentials intact for the next account-bound operation.</summary>
    /// <param name="status">A temporary or ambiguous response, or zero for lost connectivity.</param>
    /// <returns>Completion of the subsequent successful refresh and nutrition read.</returns>
    [TestCase(0)]
    [TestCase(400)]
    [TestCase(408)]
    [TestCase(429)]
    [TestCase(503)]
    public async Task UnconfirmedRefreshKeepsTheOriginalSession(int status)
    {
        var persistence = await SeedSessionAsync(new MemorySecureStorage());
        var handler = new ScriptedHttpHandler(
            _ => status == 0 ? throw new HttpRequestException("offline") : RefreshError(status, "temporary_failure"),
            _ => ScriptedHttpHandler.Json(Rotated),
            request =>
            {
                Assert.That(request.Headers.Authorization!.Parameter, Does.EndWith(".replacement"));
                return ScriptedHttpHandler.Json("[]");
            });
        using var http = new HttpClient(handler);
        var service = new SupabaseSessionService(Config, persistence, http);
        Assert.ThrowsAsync<NutritionConnectionException>(() => service.RpcJsonAsync("mobile_foods", new { }));
        Assert.That((await persistence.LoadSessionAsync())!.RefreshToken, Is.EqualTo("fake-refresh"));
        Assert.That(await service.RpcJsonAsync("mobile_foods", new { }), Is.EqualTo("[]"));
        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Creates a structured authentication rejection without live credentials.</summary>
    /// <param name="status">The simulated HTTP status.</param>
    /// <param name="code">The server's machine-readable reason.</param>
    /// <returns>The scripted rejection response.</returns>
    private static HttpResponseMessage RefreshError(int status, string code)
    {
        var response = ScriptedHttpHandler.Json($$"""{"code":{{status}},"error_code":"{{code}}","msg":"private details"}""");
        response.StatusCode = (HttpStatusCode)status;
        return response;
    }

    /// <summary>Clears the rejected session only after definitive provider confirmation.</summary>
    /// <param name="reason">The authentication service's invalidation code.</param>
    /// <returns>Completion of rejection and subsequent signed-out checks.</returns>
    [TestCase("refresh_token_not_found")]
    [TestCase("refresh_token_already_used")]
    [TestCase("session_expired")]
    [TestCase("session_not_found")]
    public async Task ConfirmedRevocationClearsStoredSession(string reason)
    {
        var persistence = await SeedSessionAsync(new MemorySecureStorage());
        using var http = new HttpClient(new ScriptedHttpHandler(_ => RefreshError(400, reason)));
        var service = new SupabaseSessionService(Config, persistence, http);
        var failure = Assert.ThrowsAsync<DataStoreException>(() => service.GetImageSessionAsync());
        Assert.That(failure!.Message, Does.Contain("Sign in").And.Not.Contain("private details"));
        Assert.That(await persistence.LoadSessionAsync(), Is.Null);
        Assert.That(await service.AccountAsync(), Is.Null);
    }

    /// <summary>Keeps project access failures separate from offline fallback and confirmed revocation.</summary>
    /// <param name="status">The gateway's rejection status.</param>
    /// <returns>Completion of access denial and storage checks.</returns>
    [TestCase(401)]
    [TestCase(403)]
    public async Task DeniedProjectAccessKeepsCredentialsWithoutDispatch(int status)
    {
        var persistence = await SeedSessionAsync(new MemorySecureStorage());
        var handler = new ScriptedHttpHandler(_ => RefreshError(status, "not_authorized"));
        using var http = new HttpClient(handler);
        var service = new SupabaseSessionService(Config, persistence, http);
        var failure = Assert.ThrowsAsync<DataStoreException>(() => service.RpcJsonAsync("mobile_foods", new { }));
        Assert.That(failure!.Message, Does.Contain("project access").And.Not.Contain("private details"));
        Assert.That(handler.RpcBodies, Is.Empty);
        Assert.That((await persistence.LoadSessionAsync())!.RefreshToken, Is.EqualTo("fake-refresh"));
    }

    /// <summary>Prevents an unexpected refresh identity from replacing the stored owner or dispatching a write.</summary>
    /// <returns>Completion of the original account check.</returns>
    [Test]
    public async Task RenewalCannotChangeTheOwner()
    {
        var persistence = await SeedSessionAsync(new MemorySecureStorage());
        var handler = new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(Rotated.Replace("11111111-", "22222222-")));
        using var http = new HttpClient(handler);
        var service = new SupabaseSessionService(Config, persistence, http);
        Assert.ThrowsAsync<DataStoreException>(() => service.RpcJsonAsync("mobile_save_food", new { }));
        Assert.That(handler.RpcBodies, Is.Empty);
        Assert.That((await persistence.LoadSessionAsync())!.RefreshToken, Is.EqualTo("fake-refresh"));
    }

    /// <summary>Retains a rotated credential in memory until a failed secure write can be retried.</summary>
    /// <returns>Completion of persistence without a second token exchange.</returns>
    [Test]
    public async Task RotationRetriesSecureStorageAfterUnlock()
    {
        var storage = new MemorySecureStorage();
        var persistence = await SeedSessionAsync(storage);
        var handler = new ScriptedHttpHandler(_ =>
        {
            storage.Locked = true;
            return ScriptedHttpHandler.Json(Rotated);
        });
        using var http = new HttpClient(handler);
        var service = new SupabaseSessionService(Config, persistence, http);
        Assert.ThrowsAsync<DataStoreException>(() => service.GetImageSessionAsync());
        storage.Locked = false;
        Assert.That((await service.GetImageSessionAsync()).Token, Does.EndWith(".replacement"));
        Assert.That((await persistence.LoadSessionAsync())!.RefreshToken, Is.EqualTo("rotated-fixture"));
    }

    /// <summary>Restores on the Android synchronization path with an empty queue after a temporary outage.</summary>
    /// <returns>Completion of automatic renewal and a second process launch.</returns>
    [Test]
    public async Task ReconnectRenewsAnIdleAccountWithoutQueuedWrites()
    {
        using var files = new TemporaryAppFiles();
        var storage = new MemorySecureStorage();
        var persistence = await SeedSessionAsync(storage);
        var handler = new ScriptedHttpHandler(_ => throw new HttpRequestException("offline"),
            _ => ScriptedHttpHandler.Json(Rotated));
        using var http = new HttpClient(handler);
        var service = new SupabaseSessionService(Config, persistence, http);
        Assert.That(await service.AccountAsync(), Is.EqualTo("owner@example.invalid"));
        var offline = new NutritionOfflineStorage(persistence, storage, Config, files);
        var network = new TestConnectivity { NetworkAccess = NetworkAccess.Internet };
        var store = new SupabaseNutritionStore(service, offline, network);
        await store.RunScheduledSyncAsync(default);
        Assert.That(handler.Remaining, Is.Zero);
        Assert.That((await persistence.LoadSessionAsync())!.RefreshToken, Is.EqualTo("rotated-fixture"));
        var reopened = new SupabaseSessionService(Config, new SupabaseSessionStorage(storage, Config), http);
        Assert.That((await reopened.GetImageSessionAsync()).Token, Does.EndWith(".replacement"));
    }

    /// <summary>Retries a pre-dispatch expiry once, keeping the original request body and owner.</summary>
    /// <returns>Completion of the rejected and retried request.</returns>
    [Test]
    public async Task ServerExpiryRefreshesOnceWithoutChangingRpcArguments()
    {
        var persistence = await SeedSessionAsync(new MemorySecureStorage(), false);
        var handler = new ScriptedHttpHandler(_ => ExpiredAccessResponse(), _ => ScriptedHttpHandler.Json(Rotated),
            request =>
            {
                Assert.That(request.Headers.Authorization!.Parameter, Does.EndWith(".replacement"));
                return ScriptedHttpHandler.Json("[]");
            });
        using var http = new HttpClient(handler);
        var service = new SupabaseSessionService(Config, persistence, http);
        await service.RpcJsonAsync("mobile_foods", new { after_id = 123 });
        Assert.That(handler.RpcBodies, Has.Count.EqualTo(2));
        Assert.That(handler.RpcBodies[1], Is.EqualTo(handler.RpcBodies[0]));
    }

    /// <summary>Represents PostgREST refusing the expired credential before calling a function.</summary>
    /// <returns>The synthetic unauthorized response.</returns>
    private static HttpResponseMessage ExpiredAccessResponse()
    {
        var response = ScriptedHttpHandler.Json("""{"code":"PGRST303","message":"JWT expired"}""");
        response.StatusCode = HttpStatusCode.Unauthorized;
        return response;
    }

    /// <summary>Stops after one renewal when the server also rejects the replacement credential.</summary>
    /// <returns>Completion of the bounded retry and secure storage check.</returns>
    [Test]
    public async Task RepeatedAccessRejectionDoesNotLoopOrEraseTheRefreshToken()
    {
        var persistence = await SeedSessionAsync(new MemorySecureStorage(), false);
        var handler = new ScriptedHttpHandler(_ => ExpiredAccessResponse(), _ => ScriptedHttpHandler.Json(Rotated),
            _ => ExpiredAccessResponse());
        using var http = new HttpClient(handler);
        var service = new SupabaseSessionService(Config, persistence, http);
        Assert.ThrowsAsync<DataStoreException>(() => service.RpcJsonAsync("mobile_foods", new { }));
        Assert.That(handler.Remaining, Is.Zero);
        Assert.That((await persistence.LoadSessionAsync())!.RefreshToken, Is.EqualTo("rotated-fixture"));
    }

    /// <summary>Persists a completed rotation even when the requesting view is cancelled mid-exchange.</summary>
    /// <returns>Completion of the cancellation and subsequent local logout check.</returns>
    [Test]
    public async Task CancellationDuringRefreshDoesNotDispatchOrLoseTheReplacement()
    {
        using var cancellation = new CancellationTokenSource();
        var storage = new MemorySecureStorage();
        var persistence = await SeedSessionAsync(storage);
        var handler = new ScriptedHttpHandler(_ =>
        {
            cancellation.Cancel();
            return ScriptedHttpHandler.Json(Rotated);
        }, _ => throw new HttpRequestException("offline"));
        using var http = new HttpClient(handler);
        var service = new SupabaseSessionService(Config, persistence, http);
        Assert.CatchAsync<OperationCanceledException>(() => service.RpcJsonAsync("mobile_foods", new { }, cancellation.Token));
        Assert.That(handler.RpcBodies, Is.Empty);
        Assert.That((await persistence.LoadSessionAsync())!.RefreshToken, Is.EqualTo("rotated-fixture"));
        var reopened = new SupabaseSessionService(Config, new SupabaseSessionStorage(storage, Config), http);
        Assert.ThrowsAsync<DataStoreException>(() => reopened.SignOutAsync());
        Assert.That(await service.AccountAsync(), Is.Null);
        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Checks that token expiry overrides a recent issue time even after the clock changes.</summary>
    /// <returns>Completion of renewal and verification of the new token.</returns>
    [Test]
    public async Task EarlierJwtExpiryForcesRenewal()
    {
        var persistence = await SeedSessionAsync(new MemorySecureStorage(), false);
        var original = (await persistence.LoadSessionAsync())!;
        original.AccessToken = "header.eyJleHAiOjF9.signature";
        await persistence.SaveSessionAsync(original);
        using var http = new HttpClient(new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(Rotated)));
        var service = new SupabaseSessionService(Config, persistence, http);
        Assert.That((await service.GetImageSessionAsync()).Token, Does.EndWith(".replacement"));
    }

    /// <summary>Rejects an incomplete exchange without replacing previously recoverable credentials.</summary>
    /// <returns>Completion of the secure record comparison after a malformed provider response.</returns>
    [Test]
    public async Task IncompleteRefreshDoesNotReplaceCredentials()
    {
        var persistence = await SeedSessionAsync(new MemorySecureStorage());
        using var http = new HttpClient(new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json("{}")));
        var service = new SupabaseSessionService(Config, persistence, http);
        Assert.ThrowsAsync<NutritionConnectionException>(() => service.RpcJsonAsync("mobile_foods", new { }));
        Assert.That((await persistence.LoadSessionAsync())!.RefreshToken, Is.EqualTo("fake-refresh"));
    }

    /// <summary>Checks that failed local removal cannot report successful logout or silently switch projects.</summary>
    /// <returns>Completion of sign-out after the device becomes available.</returns>
    [Test]
    public async Task LockedStorageRequiresLogoutRetry()
    {
        var storage = new MemorySecureStorage();
        var persistence = await SeedSessionAsync(storage, false);
        using var http = new HttpClient(new ScriptedHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.NoContent)));
        var service = new SupabaseSessionService(Config, persistence, http);
        storage.Locked = true;
        Assert.ThrowsAsync<DataStoreException>(() => service.SignOutAsync());
        storage.Locked = false;
        Assert.That(await service.AccountAsync(), Is.EqualTo("owner@example.invalid"));
        await service.SignOutAsync();
        Assert.That(await service.AccountAsync(), Is.Null);
    }
}
