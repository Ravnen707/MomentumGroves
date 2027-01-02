using System.Threading.Channels;
using System.Text.Json;
using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Service;
using System.Text.Json.Nodes;
using MomentumGroves.Core.Achievements;
using MomentumGroves.Infrastructure.Repositories.Supabase;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Infrastructure.Supabase;
using MomentumGroves.Mobile.Service.Supabase;
using MomentumGroves.Mobile.Tests.Infrastructure;

namespace MomentumGroves.Mobile.Tests.Data;

public sealed partial class SupabaseProviderTests
{
    private const string DirtyAchievements = """
        {
          "revision":7,"previous":null,"source":{
            "foods":1,"recipes":0,"servings":0,"finalGoal":77.625,
            "goals":{"mode":"milestone","milestones":[79]},
            "weights":{"2026-03-01":{"status":"weighed","weight":80},
                       "2026-03-02":{"status":"estimated","weight":77},
                       "2026-03-03":{"status":"weighed","weight":78.875}},
            "targets":{"byDate":{}},"fiberStart":null,"daysOff":null,
            "sick":{"2026-03-01":true},"cheat":{"2026-03-02":true},
            "done":{"2026-03-01:a":true,"2026-03-01:b":false,"2026-03-02:a":0,"broken":true},
            "entries":[{"date":"2026-03-03","type":"food","kcal":"400","protein":20,"carbs":30,"fat":15,"fiber":null}]
          }
        }
        """;
    private const string CachedAchievements = """
        {"revision":8,"source":null,"previous":{"values":{"a013":1},"journeyLimit":0}}
        """;

    /// <summary>Confirms a versioned numeric replacement using only actual measurements and live training keys.</summary>
    /// <returns>Completion of authenticated reconciliation.</returns>
    [Test]
    public async Task PublishesOnlyNumericObservationsForTheReadRevision()
    {
        var handler = new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(SignedIn),
            _ => ScriptedHttpHandler.Json(DirtyAchievements), _ => ScriptedHttpHandler.Json("true"));
        using var http = new HttpClient(handler);
        var store = await SignedInAchievementsAsync(http);
        var result = await store.RefreshAsync(new DateOnly(2026, 3, 3), default);
        Assert.That(result.NewlyEarned, Is.Not.Empty);
        Assert.That(handler.RpcBodies, Has.Count.EqualTo(2));
        using var body = JsonDocument.Parse(handler.RpcBodies[1]);
        var payload = body.RootElement;
        Assert.That(payload.GetProperty("expected_revision").GetInt64(), Is.EqualTo(7));
        Assert.That(payload.GetProperty("journey_limit").GetDecimal(), Is.EqualTo(2.375m));
        var values = payload.GetProperty("measurements");
        Assert.That(values.GetProperty("a001").GetInt32(), Is.EqualTo(1));
        Assert.That(values.GetProperty("a006").GetInt32(), Is.EqualTo(1));
        Assert.That(values.GetProperty("a021").GetInt32(), Is.EqualTo(2));
        Assert.That(values.GetProperty("a022").GetDecimal(), Is.EqualTo(1.125m));
        Assert.That(payload.GetProperty("rules").GetInt32(), Is.EqualTo(3));
        Assert.That(values.TryGetProperty("a029", out _), Is.False);
        Assert.That(values.GetProperty("a022.gain").GetDecimal(), Is.Zero);
        Assert.That(values.EnumerateObject().All(p => p.Value.ValueKind == JsonValueKind.Number), Is.True);
        Assert.That(payload.TryGetProperty("account_id", out _), Is.False);
    }

    /// <summary>Rejects stale client results and avoids duplicate announcements on retries and subsequent reads.</summary>
    /// <returns>Completion of the conflict, retry and cached visit.</returns>
    [Test]
    public async Task ConcurrentPublicationUsesTheWinningSnapshotWithoutReannouncingBadges()
    {
        var handler = new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(SignedIn),
            _ => ScriptedHttpHandler.Json(DirtyAchievements), _ => ScriptedHttpHandler.Json("false"),
            _ => ScriptedHttpHandler.Json(CachedAchievements), _ => ScriptedHttpHandler.Json(CachedAchievements));
        using var http = new HttpClient(handler);
        var store = await SignedInAchievementsAsync(http);
        for (var read = 0; read < 2; read++)
        {
            var result = await store.RefreshAsync(new DateOnly(2026, 3, 3), default);
            Assert.That(result.Summary.Points, Is.EqualTo(10));
            Assert.That(result.NewlyEarned, Is.Empty);
        }

        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Invalidates a pending snapshot when sign-out occurs during the read.</summary>
    /// <returns>Completion of the rejected publication check.</returns>
    [Test]
    public async Task SignedOutAccountCannotPublishAnEarlierSnapshot()
    {
        var storage = new MemorySecureStorage();
        var handler = new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(SignedIn), _ =>
        {
            storage.RemoveAll();
            return ScriptedHttpHandler.Json(DirtyAchievements);
        });
        using var http = new HttpClient(handler);
        var store = await SignedInAchievementsAsync(http, storage);
        Assert.ThrowsAsync<DataStoreException>(() => store.RefreshAsync(new DateOnly(2026, 3, 3), default));
        Assert.That(handler.RpcBodies, Has.Count.EqualTo(1));
    }

    /// <summary>A damaged cache must not be interpreted as a zero balance.</summary>
    /// <returns>Completion of the invalid snapshot read.</returns>
    [Test]
    public async Task MissingCachedProgressIsRejected()
    {
        var handler = new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(SignedIn),
            _ => ScriptedHttpHandler.Json("""{"source":null,"previous":null}"""));
        using var http = new HttpClient(handler);
        var store = await SignedInAchievementsAsync(http);
        Assert.ThrowsAsync<DataStoreException>(() => store.RefreshAsync(new DateOnly(2026, 3, 3), default));
        Assert.That(handler.RpcBodies, Has.Count.EqualTo(1));
    }

    /// <summary>Checks persisted diary shapes, both day flags, recurring breaks and missing fibre.</summary>
    [Test]
    public void StoredDiaryUsesDatedTargetsAndAccountFlags()
    {
        using var json = JsonDocument.Parse("""
            {
              "foods":2,"recipes":3,"servings":4,"weights":{},"goals":null,"finalGoal":null,"done":{},
              "targets":{"byDate":{"2026-03-01":{
                "profile":{"targetWeight":75},
                "goals":{"kcal":2000,"protein":100,"carbs":250,"fat":65,"fiber":30}
              }}},
              "sick":{"2026-03-01":true},"cheat":{"2026-03-02":true,"2026-03-04":false},
              "fiberStart":"2026-03-01","daysOff":["03-03"],
              "entries":[
                {"date":"2026-03-01","type":"food","kcal":2000,"protein":100,"carbs":250,"fat":65,"fiber":30},
                {"date":"2026-03-02","type":"food","kcal":2000,"protein":100,"carbs":250,"fat":65,"fiber":30},
                {"date":"2026-03-03","type":"food","kcal":2000,"protein":100,"carbs":250,"fat":65,"fiber":30},
                {"date":"2026-03-04","type":"food","kcal":"2000","protein":100,"carbs":250,"fat":65,"fiber":30},
                {"date":"2026-03-05","type":"drink","kcal":2000,"protein":100,"carbs":250,"fat":65,"fiber":null}
              ]
            }
            """);
        var source = AchievementSourceMapper.Read(json.RootElement);
        var values = AchievementEngine.Calculate(source, new DateOnly(2026, 3, 5)).Values;
        Assert.That(values[AchievementCatalog.EnergyBalance], Is.EqualTo(2));
        Assert.That(values[AchievementCatalog.CompleteNutrition], Is.EqualTo(1));
        Assert.That(values[AchievementCatalog.NutritionJournal], Is.EqualTo(5));
        Assert.That(values[AchievementCatalog.MealLogging], Is.EqualTo(4));
        Assert.That(values[AchievementCatalog.FoodCollector], Is.EqualTo(2));
        Assert.That(values[AchievementCatalog.MasterChef], Is.EqualTo(3));
        Assert.That(values[AchievementCatalog.PortionMaster], Is.EqualTo(4));
    }

    /// <summary>Two sessions sharing one client must never reuse the previous account's summary.</summary>
    /// <returns>Completion of both account reads.</returns>
    [Test]
    public async Task ReplacingSessionReadsTheNewAccountOnly()
    {
        var other = JsonNode.Parse(SignedIn)!;
        other["user"]!["id"] = "21212121-1111-2222-3333-444444444444";
        other["user"]!["email"] = "other@example.invalid";
        var storage = new MemorySecureStorage();
        var handler = new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(SignedIn),
            _ => ScriptedHttpHandler.Json(CachedAchievements), _ => ScriptedHttpHandler.Json(other.ToJsonString()),
            _ => ScriptedHttpHandler.Json("""{"source":null,"previous":{"values":{"a013":0}}}"""));
        using var http = new HttpClient(handler);
        var store = await SignedInAchievementsAsync(http, storage);
        var today = new DateOnly(2026, 3, 3);
        Assert.That((await store.RefreshAsync(today, default)).Summary.Points, Is.EqualTo(10));
        var replacement = new SupabaseSessionService(Config, new SupabaseSessionStorage(storage, Config), http);
        await replacement.SignInAsync("other@example.invalid", "fake-password");
        var current = await store.RefreshAsync(today, default);
        Assert.That(current.Summary.Points, Is.Zero);
        Assert.That(current.NewlyEarned, Is.Empty);
        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Repeated stale revisions must surface a conflict instead of publishing stale or local results.</summary>
    /// <returns>Completion of bounded conflict handling.</returns>
    [Test]
    public async Task ContinuousChangesRejectStalePublication()
    {
        var handler = new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(SignedIn),
            _ => ScriptedHttpHandler.Json(DirtyAchievements), _ => ScriptedHttpHandler.Json("false"),
            _ => ScriptedHttpHandler.Json(DirtyAchievements), _ => ScriptedHttpHandler.Json("false"),
            _ => ScriptedHttpHandler.Json(DirtyAchievements), _ => ScriptedHttpHandler.Json("false"));
        using var http = new HttpClient(handler);
        var store = await SignedInAchievementsAsync(http);
        Assert.ThrowsAsync<DataStoreException>(() => store.RefreshAsync(new DateOnly(2026, 3, 3), default));
        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Reconciles authenticated source writes without a page and avoids a publication feedback loop.</summary>
    /// <returns>Completion of the scripted foreground session.</returns>
    [Test]
    public async Task ConfirmedCloudWritesAutomaticallyRevokeAndRecoverPoints()
    {
        var handler = new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(SignedIn),
            _ => ScriptedHttpHandler.Json(CachedAchievements),
            _ => ScriptedHttpHandler.Json("""{"status":"deleted"}"""),
            _ => ScriptedHttpHandler.Json(FoodSnapshot(1, 0)), _ => ScriptedHttpHandler.Json("true"),
            _ => ScriptedHttpHandler.Json("""{"status":"saved"}"""),
            _ => ScriptedHttpHandler.Json(FoodSnapshot(0, 1)), _ => ScriptedHttpHandler.Json("true"),
            _ => ScriptedHttpHandler.Json(CachedAchievements));
        using var http = new HttpClient(handler);
        var persistence = new SupabaseSessionStorage(new MemorySecureStorage(), Config);
        var session = new SupabaseSessionService(Config, persistence, http);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        var monitor = new AchievementMonitor(new SupabaseAchievementStore(session), new DataProvider(true));
        session.RpcCompleted += monitor.OnRpcCompleted;
        await ObserveFoodChangesAsync(session, monitor);
        Assert.That(handler.Remaining, Is.Zero);
        Assert.That(handler.RpcBodies, Has.Count.EqualTo(8));
    }

    /// <summary>Provides a source snapshot in which only the account's food collection changes.</summary>
    /// <param name="before">Committed food count.</param>
    /// <param name="after">New live food count.</param>
    /// <returns>The isolated RPC response.</returns>
    private static string FoodSnapshot(int before, int after)
    {
        var data = JsonNode.Parse(DirtyAchievements)!;
        data["previous"] = new JsonObject { ["values"] = new JsonObject { ["a013"] = before } };
        var source = data["source"]!;
        source["foods"] = after;
        source["entries"] = new JsonArray();
        source["done"] = new JsonObject();
        source["weights"] = new JsonObject();
        source["finalGoal"] = source["goals"] = null;
        return data.ToJsonString();
    }

    /// <summary>Observes automatic notifications, reversals and the next foreground revision check.</summary>
    /// <param name="session">Scripted session used for source writes.</param>
    /// <param name="monitor">Application-level observer.</param>
    /// <returns>Completion of the simulated edit sequence.</returns>
    private static async Task ObserveFoodChangesAsync(SupabaseSessionService session, AchievementMonitor monitor)
    {
        var balances = Channel.CreateUnbounded<int>();
        var messages = Channel.CreateUnbounded<string>();
        monitor.Refreshed += summary => balances.Writer.TryWrite(summary.Points);
        monitor.Congratulations += message => messages.Writer.TryWrite(message);
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = lifetime.Token;
        var running = monitor.RunAsync(token);
        try
        {
            Assert.That(await balances.Reader.ReadAsync(token), Is.EqualTo(10));
            await session.RpcJsonAsync("mobile_delete_food", new { food_id = 1 }, token);
            Assert.That(await balances.Reader.ReadAsync(token), Is.Zero);
            Assert.That(messages.Reader.TryRead(out _), Is.False);
            await session.RpcJsonAsync("mobile_save_food", new { food_id = 1 }, token);
            Assert.That(await balances.Reader.ReadAsync(token), Is.EqualTo(10));
            Assert.That(await messages.Reader.ReadAsync(token), Does.Contain("Food Collector"));
            monitor.RequestRefresh();
            Assert.That(await balances.Reader.ReadAsync(token), Is.EqualTo(10));
            Assert.That(messages.Reader.TryRead(out _), Is.False);
        }
        finally
        {
            lifetime.Cancel();
            await running;
        }
    }

    /// <summary>Creates an isolated authenticated achievement client with scripted transport.</summary>
    /// <param name="http">Test-owned HTTP client.</param>
    /// <param name="storage">Optional synthetic storage for sign-out simulation.</param>
    /// <returns>A store bound to the fixture account.</returns>
    private static async Task<SupabaseAchievementStore> SignedInAchievementsAsync(HttpClient http,
        MemorySecureStorage? storage = null)
    {
        var persistence = new SupabaseSessionStorage(storage ?? new MemorySecureStorage(), Config);
        var session = new SupabaseSessionService(Config, persistence, http);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        return new SupabaseAchievementStore(session);
    }
}
