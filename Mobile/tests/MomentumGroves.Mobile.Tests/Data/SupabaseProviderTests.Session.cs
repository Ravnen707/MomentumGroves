using System.Net;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Data.Supabase;
using MomentumGroves.Mobile.Infrastructure.Supabase;
using MomentumGroves.Mobile.Service.Supabase;
using MomentumGroves.Mobile.Tests.Infrastructure;

namespace MomentumGroves.Mobile.Tests.Data;

public partial class SupabaseProviderTests
{
    /// <summary>Signs in to an isolated scripted server with no device credentials.</summary>
    /// <param name="http">Client owned by the test case.</param>
    /// <returns>The authenticated session for the scripted account.</returns>
    private static async Task<SupabaseSessionService> SignInAsync(HttpClient http)
    {
        var persistence = new SupabaseSessionStorage(new MemorySecureStorage(), Config);
        var session = new SupabaseSessionService(Config, persistence, http);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        return session;
    }

    /// <summary>Checks local credential removal even when remote revocation is unavailable.</summary>
    /// <param name="lostConnection">Whether the revoke request loses connectivity.</param>
    /// <returns>The completed local sign-out and access rejection checks.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task SignOutAlwaysClearsLocalAccess(bool lostConnection)
    {
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        var handler = new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request => lostConnection ? throw new HttpRequestException("offline") : new HttpResponseMessage(HttpStatusCode.NoContent));
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config, persistence, http);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        Assert.That(await session.AccountAsync(), Is.EqualTo("owner@example.invalid"));
        if (lostConnection)
        {
            var error = Assert.ThrowsAsync<DataStoreException>(() => session.SignOutAsync());
            Assert.That(error!.Message, Does.Contain("could not revoke"));
        }
        else
        {
            await session.SignOutAsync();
        }

        Assert.That(await persistence.LoadSessionAsync(), Is.Null);
        Assert.That(await session.AccountAsync(), Is.Null);
        Assert.ThrowsAsync<DataStoreException>(() => session.GetImageSessionAsync());
        Assert.ThrowsAsync<DataStoreException>(() => session.RpcJsonAsync("mobile_food_diary", new { }));
        await session.SignOutAsync();
        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Checks that failed RPCs distinguish retryable outages from permanent rejections without leaking provider details.</summary>
    /// <param name="status">HTTP response code.</param>
    /// <param name="diagnostic">Expected recovery hint, or null for a deferred nutrition operation.</param>
    /// <returns>The completed transport classification check.</returns>
    [TestCase(400, "configuration")]
    [TestCase(401, "session")]
    [TestCase(403, "cannot access")]
    [TestCase(429, "configuration")]
    [TestCase(500, null)]
    [TestCase(503, null)]
    public async Task RejectedRpcUsesTheOriginalAccountAndSafeDiagnostics(int status, string? diagnostic)
    {
        var handler = new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request =>
            {
                Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
                Assert.That(request.RequestUri!.AbsoluteUri, Is.EqualTo("https://momentum.invalid/rest/v1/rpc/mobile_foods"));
                Assert.That(request.Headers.GetValues("Content-Profile").Single(), Is.EqualTo("momentum_groves"));
                Assert.That(request.Headers.GetValues("apikey").Single(), Is.EqualTo(Config.Key));
                Assert.That(request.Headers.Authorization!.Scheme, Is.EqualTo("Bearer"));
                Assert.That(request.Headers.Authorization.Parameter, Does.EndWith(".signature"));
                var response = ScriptedHttpHandler.Json("sensitive provider details");
                response.StatusCode = (HttpStatusCode)status;
                return response;
            });
        using var http = new HttpClient(handler);
        var session = await SignInAsync(http);
        if (diagnostic is null)
        {
            Assert.ThrowsAsync<NutritionConnectionException>(() => session.RpcJsonAsync("mobile_foods", new { }));
        }
        else
        {
            var error = Assert.ThrowsAsync<DataStoreException>(() => session.RpcJsonAsync("mobile_foods", new { }));
            Assert.That(error!.Message, Does.Contain(diagnostic).And.Not.Contain("sensitive"));
        }

        Assert.That(handler.Remaining, Is.Zero);
        Assert.That(await session.AccountAsync(), Is.EqualTo("owner@example.invalid"));
    }

    /// <summary>Checks cancellation, missing data and recovery using the same serialized session.</summary>
    /// <returns>The completed read and retry check.</returns>
    [Test]
    public async Task CancelledAndRejectedCallsReleaseTheSessionGate()
    {
        using var cancellation = new CancellationTokenSource();
        var handler = new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request =>
            {
                cancellation.Cancel();
                return ScriptedHttpHandler.Json("[]");
            },
            request => ScriptedHttpHandler.Json("  "),
            request => ScriptedHttpHandler.Json("null"),
            request => throw new HttpRequestException("offline"),
            request => ScriptedHttpHandler.Json("[]"));
        using var http = new HttpClient(handler);
        var session = await SignInAsync(http);
        var store = new SupabaseFoodStore(session);
        Assert.ThrowsAsync<DataStoreException>(() => session.RpcJsonAsync("../other", new { }));
        Assert.ThrowsAsync<DataStoreException>(() => session.RpcJsonAsync("", new { }));
        Assert.CatchAsync<OperationCanceledException>(() => store.GetFoodsAsync(cancellation.Token));
        Assert.CatchAsync<OperationCanceledException>(() => store.GetFoodsAsync(cancellation.Token));
        Assert.That(handler.Remaining, Is.EqualTo(4));
        Assert.ThrowsAsync<DataStoreException>(() => session.RpcJsonAsync("mobile_foods", new { }));
        Assert.ThrowsAsync<DataStoreException>(() => store.GetFoodsAsync());
        var offline = Assert.ThrowsAsync<DataStoreException>(() => store.GetFoodsAsync());
        Assert.That(offline!.Message, Does.Contain("unreachable"));
        Assert.That(await store.GetFoodsAsync(), Is.Empty);
        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Checks stale or rejected credentials before the app can persist a session.</summary>
    /// <param name="status">Authentication server status.</param>
    /// <param name="code">Provider error code.</param>
    /// <param name="message">Safe action for the user.</param>
    /// <returns>The completed failed authentication check.</returns>
    [TestCase(400, "invalid_credentials", "rejected")]
    [TestCase(401, "invalid_credentials", "rejected")]
    [TestCase(403, "invalid_credentials", "rejected")]
    [TestCase(500, "unexpected_failure", "unavailable")]
    [TestCase(400, "session_not_found", "expired")]
    [TestCase(400, "refresh_token_not_found", "expired")]
    [TestCase(400, "refresh_token_already_used", "expired")]
    public async Task FailedSignInLeavesNoCredentials(int status, string code, string message)
    {
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        using var http = new HttpClient(new ScriptedHttpHandler(request =>
        {
            var response = ScriptedHttpHandler.Json($$"""{"code":{{status}},"error_code":"{{code}}","msg":"private details"}""");
            response.StatusCode = (HttpStatusCode)status;
            return response;
        }));
        var session = new SupabaseSessionService(Config, persistence, http);
        var error = Assert.ThrowsAsync<DataStoreException>(() => session.SignInAsync("owner@example.invalid", "fake-password"));
        Assert.That(error!.Message, Does.Contain(message).And.Not.Contain("private details"));
        Assert.That(await persistence.LoadSessionAsync(), Is.Null);
        Assert.That(await session.AccountAsync(), Is.Null);
    }

    /// <summary>Rejects missing typed responses and stale account access without invalidating the active session.</summary>
    /// <param name="emptyResponse">An HTTP success body without a usable result.</param>
    /// <returns>The subsequent authenticated round trip with exact numeric identifiers.</returns>
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("null")]
    public async Task RejectedAccountAndMissingResultDoNotCorruptTheNextTypedRequest(string emptyResponse)
    {
        const string response = """{"id":9007199254740993,"amount":0.000000000000123456789}""";
        var handler = new ScriptedHttpHandler(
            request => ScriptedHttpHandler.Json(SignedIn),
            request => ScriptedHttpHandler.Json(emptyResponse),
            request => ScriptedHttpHandler.Json(response));
        using var http = new HttpClient(handler);
        var session = await SignInAsync(http);
        var mismatch = Assert.ThrowsAsync<DataStoreException>(() =>
            session.RpcJsonAsync("mobile_foods", new { }, expectedAccount: "22222222-2222-2222-2222-222222222222"));
        Assert.That(mismatch!.Message, Does.Contain("account changed"));
        Assert.That(handler.Remaining, Is.EqualTo(2));
        Assert.ThrowsAsync<DataStoreException>(() => session.RpcAsync<Dictionary<string, decimal>>("mobile_foods", new { }));
        var result = await session.RpcAsync<Dictionary<string, decimal>>("mobile_foods",
            new { cursor = 9007199254740993L, amount = 0.000000000000123456789m });
        Assert.That(result["id"], Is.EqualTo(9007199254740993m));
        Assert.That(result["amount"], Is.EqualTo(0.000000000000123456789m));
        using var sent = System.Text.Json.JsonDocument.Parse(handler.RpcBodies.Last());
        Assert.That(sent.RootElement.GetProperty("cursor").GetInt64(), Is.EqualTo(9007199254740993L));
        Assert.That(sent.RootElement.GetProperty("amount").GetDecimal(), Is.EqualTo(0.000000000000123456789m));
        Assert.That(handler.Remaining, Is.Zero);
    }
}
