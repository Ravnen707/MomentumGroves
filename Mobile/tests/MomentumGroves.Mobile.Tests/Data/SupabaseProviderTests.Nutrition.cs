using System.Text.Json.Nodes;
using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Infrastructure.Supabase;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.Service.Supabase;
using MomentumGroves.Mobile.Tests.Infrastructure;
using MomentumGroves.Mobile.ViewModels;

namespace MomentumGroves.Mobile.Tests.Data;

public partial class SupabaseProviderTests
{
    private static readonly DateOnly DiaryDate = new(2026, 6, 15);
    private const string EmptyDay = """{"status":"ok","date":"2026-06-15","entries":[],"fiberActive":true}""";
    private const string FlagsSaved = """{"status":"saved","sickDay":true,"cheatDay":false}""";

    /// <summary>Checks that a copy survives restart as one independent insert for the destination date.</summary>
    /// <returns>Completion of the isolated offline replay.</returns>
    [Test]
    public async Task CopiedMealReplaysAsNewRegistration()
    {
        using var files = new TemporaryAppFiles();
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        var network = new TestConnectivity();
        var original = CreateBreakfast();
        var destination = DiaryDate.AddDays(1);
        var copy = DiaryPortions.Copy(original, destination);
        var saved = """{"status":"saved","version":"copy","entry":""" + copy.ToJsonString() + "}";
        var handler = new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(SignedIn),
            _ => ScriptedHttpHandler.Json(saved));
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config, persistence, http);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        var store = new SupabaseNutritionStore(session, new NutritionOfflineStorage(persistence, storage, Config, files), network);
        Assert.ThrowsAsync<NutritionQueuedException>(() => store.SaveEntryAsync(destination, copy, null));
        var reopened = new SupabaseNutritionStore(session, new NutritionOfflineStorage(persistence, storage, Config, files), network);
        await VerifyBreakfastReplayAsync(reopened, network, handler, copy);
        var request = JsonNode.Parse(handler.RpcBodies.Single())!;
        Assert.That(request["selected_date"]!.ToString(), Is.EqualTo("2026-06-16"));
        Assert.That(request["expected_version"], Is.Null);
        Assert.That(copy["id"]!.ToString(), Is.Not.EqualTo(original["id"]!.ToString()));
        Assert.That(original["date"]!.ToString(), Is.EqualTo("2026-06-15"));
    }

    /// <summary>Verifies that a combined registration survives offline storage and replay as one write.</summary>
    /// <returns>The completed offline save, reopen and replay check.</returns>
    [Test]
    public async Task QueuedMealReplaysOnceWithBothIngredients()
    {
        using var files = new TemporaryAppFiles();
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        var network = new TestConnectivity();
        var entry = CreateBreakfast();
        var saved = """{"status":"saved","version":"v1","entry":""" + entry.ToJsonString() + "}";
        var handler = new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(SignedIn),
            _ => ScriptedHttpHandler.Json(saved));
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config, persistence, http);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        var offline = new NutritionOfflineStorage(persistence, storage, Config, files);
        var editor = new DiaryEditorViewModel(new SupabaseNutritionStore(session, offline, network), DiaryDate, entry,
            null);
        Assert.ThrowsAsync<NutritionQueuedException>(() => editor.SaveAsync(entry));

        var reopened = new NutritionOfflineStorage(persistence, storage, Config, files);
        await VerifyBreakfastReplayAsync(new SupabaseNutritionStore(session, reopened, network), network, handler,
            entry);
    }

    /// <summary>Creates a synthetic mixed-unit meal with a known combined energy value.</summary>
    /// <returns>One registration containing two ordered ingredients.</returns>
    private static JsonObject CreateBreakfast()
    {
        var oats = DiaryPortions.Create(DiaryDate, false, new NutritionFood(1, "Oats", "g", 80, 4, 8, 2, 1));
        var milk = DiaryPortions.Create(DiaryDate, false, new NutritionFood(2, "Milk", "ml", 40, 2, 4, 1, null));
        return DiaryPortions.Combine(oats, "Breakfast", "Morning", [oats, milk]);
    }

    /// <summary>Checks the persisted identity and the sole outgoing diary payload across repeated syncs.</summary>
    /// <param name="store">The reopened account-scoped store.</param>
    /// <param name="network">Synthetic connection restored after reading the queue.</param>
    /// <param name="handler">The isolated transport recording submitted requests.</param>
    /// <param name="entry">The initial snapshot before queue serialization.</param>
    /// <returns>The completed replay and acknowledgement assertions.</returns>
    private static async Task VerifyBreakfastReplayAsync(SupabaseNutritionStore store, TestConnectivity network,
        ScriptedHttpHandler handler, JsonObject entry)
    {
        var pending = (await store.PendingAsync()).Single();
        Assert.That(pending.Arguments["entry"]!["id"]!.ToString(), Is.EqualTo(entry["id"]!.ToString()));
        network.NetworkAccess = NetworkAccess.Internet;
        await store.RunScheduledSyncAsync(default);
        await store.RunScheduledSyncAsync(default);
        var sent = JsonNode.Parse(handler.RpcBodies.Single())!["entry"]!;
        Assert.That(sent["name"]!.ToString(), Is.EqualTo("Breakfast"));
        Assert.That(sent["notes"]!.ToString(), Is.EqualTo("Morning"));
        Assert.That(sent["ingredientItems"]![0]!["name"]!.ToString(), Is.EqualTo("Oats"));
        Assert.That(sent["ingredientItems"]![1]!["name"]!.ToString(), Is.EqualTo("Milk"));
        Assert.That(sent["kcal"]!.GetValue<double>(), Is.EqualTo(120));
        Assert.That(JsonNode.DeepEquals(sent, entry), Is.True);
        Assert.That(await store.PendingAsync(), Is.Empty);
    }

    /// <summary>Checks durable queue ownership, duplicate prevention, cancellation and confirmed cache updates.</summary>
    /// <param name="access">Initial connectivity without internet access.</param>
    /// <returns>The completed offline and replay workflow.</returns>
    [TestCase(NetworkAccess.None)]
    [TestCase(NetworkAccess.Local)]
    public async Task OfflineFlagsSurviveRestartAndReplayOnlyOnce(NetworkAccess access)
    {
        using var files = new TemporaryAppFiles();
        var network = new TestConnectivity { NetworkAccess = NetworkAccess.Internet };
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        var handler = new ScriptedHttpHandler(
            request => ScriptedHttpHandler.Json(SignedIn),
            request => ScriptedHttpHandler.Json(EmptyDay),
            request =>
            {
                Assert.That(request.RequestUri!.AbsolutePath,
                    Is.EqualTo("/rest/v1/rpc/mobile_save_nutrition_day_flags"));
                return ScriptedHttpHandler.Json(FlagsSaved);
            });
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config, persistence, http);
        var offline = new NutritionOfflineStorage(persistence, storage, Config, files);
        var store = new SupabaseNutritionStore(session, offline, network);
        Assert.That(await store.PendingAsync(), Is.Empty);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        var day = await store.ReadDayAsync(DiaryDate, default);
        Assert.That(day.IsCached, Is.False);
        network.NetworkAccess = access;
        var changes = 0;
        store.QueueChanged += (sender, arguments) => changes++;
        Assert.ThrowsAsync<NutritionQueuedException>(() => store.SaveFlagsAsync(DiaryDate, day, true, false));
        var queued = (await store.PendingAsync()).Single();
        Assert.That(queued.State, Is.EqualTo("Pending"));
        Assert.That(queued.Arguments["sick_day"]!.GetValue<bool>(), Is.True);
        Assert.ThrowsAsync<DataStoreException>(() => store.SaveFlagsAsync(DiaryDate, day, false, true));
        Assert.That(changes, Is.EqualTo(1));
        var reopened = new SupabaseNutritionStore(session,
            new NutritionOfflineStorage(persistence, storage, Config, files), network);
        await reopened.RunScheduledSyncAsync(default);
        Assert.That((await reopened.ReadDayAsync(DiaryDate, default)).SickDay, Is.False);
        Assert.ThrowsAsync<DataStoreException>(() => reopened.ReadDayAsync(DiaryDate.AddDays(1), default));
        network.NetworkAccess = NetworkAccess.Internet;
        await reopened.RunScheduledSyncAsync(new CancellationToken(true));
        Assert.That((await reopened.PendingAsync()).Single().Id, Is.EqualTo(queued.Id));
        Assert.That(handler.Remaining, Is.EqualTo(1));
        await reopened.RunScheduledSyncAsync(default);
        await reopened.RunScheduledSyncAsync(default);
        Assert.That(handler.Remaining, Is.Zero);
        Assert.That(await reopened.PendingAsync(), Is.Empty);
        Assert.That(reopened.SyncRevision, Is.EqualTo(1));
        network.NetworkAccess = access;
        var confirmed = await reopened.ReadDayAsync(DiaryDate, default);
        Assert.That(confirmed.IsCached, Is.True);
        Assert.That(confirmed.SickDay, Is.True);
        Assert.That(confirmed.CheatDay, Is.False);
    }

    /// <summary>Checks that rejected replay requires a user decision and cannot overwrite a concurrent change.</summary>
    /// <returns>The completed conflict and discard workflow.</returns>
    [Test]
    public async Task ConflictingReplayRetainsOnlyTheSelectedPendingChangeUntilDiscarded()
    {
        using var files = new TemporaryAppFiles();
        var network = new TestConnectivity();
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        var handler = new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request => ScriptedHttpHandler.Json("""{"status":"conflict"}"""),
            request => ScriptedHttpHandler.Json(FlagsSaved));
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config, persistence, http);
        var store = new SupabaseNutritionStore(session,
            new NutritionOfflineStorage(persistence, storage, Config, files), network);
        var day = new DiaryDay("ok", "2026-06-15", [], false, false, true);
        Assert.ThrowsAsync<DataStoreException>(() => store.SaveFlagsAsync(DiaryDate, day, true, false));
        await session.SignInAsync("owner@example.invalid", "fake-password");
        Assert.ThrowsAsync<NutritionQueuedException>(() => store.SaveFlagsAsync(DiaryDate, day, true, false));
        var original = (await store.PendingAsync()).Single();
        Assert.ThrowsAsync<NutritionQueuedException>(() =>
            store.SaveFlagsAsync(DiaryDate.AddDays(1), day with { Date = "2026-06-16" }, true, false));
        network.NetworkAccess = NetworkAccess.Internet;
        await store.RunScheduledSyncAsync(default);
        var conflict = (await store.PendingAsync()).Single();
        Assert.That(conflict.Id, Is.EqualTo(original.Id));
        Assert.That(conflict.State, Is.EqualTo("Conflict"));
        Assert.That(store.SyncRevision, Is.EqualTo(1));
        await store.DiscardPendingAsync(Guid.NewGuid());
        await store.RunScheduledSyncAsync(default);
        Assert.That((await store.PendingAsync()).Single().State, Is.EqualTo("Conflict"));
        await store.DiscardPendingAsync(original.Id);
        Assert.That(await store.PendingAsync(), Is.Empty);
        Assert.That(handler.Remaining, Is.Zero);
    }

    private const string HistoricalEntry = """
                                           {"id":"meal-1","name":"Oats","date":"2026-06-15","grams":30,"kcal":3.702,"protein":1,"carbs":0,"fat":0,"fiber":null}
                                           """;

    /// <summary>Reconciles a lost registration acknowledgement by ID and exact snapshot without resubmitting.</summary>
    /// <param name="scenario">Confirmed server state following transport failure.</param>
    /// <param name="expectedState">Expected outstanding review state, or null for a confirmed registration.</param>
    /// <returns>The completed durable reconciliation check.</returns>
    [TestCase("absent", "Review required")]
    [TestCase("changed", "Conflict")]
    [TestCase("identical", null)]
    public async Task LostRegistrationResponseRequiresExactConfirmation(string scenario, string? expectedState)
    {
        using var files = new TemporaryAppFiles();
        var network = new TestConnectivity { NetworkAccess = NetworkAccess.Internet };
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        var snapshot = scenario == "changed" ? HistoricalEntry.Replace("3.702", "99") : HistoricalEntry;
        var response = scenario == "absent"
            ? EmptyDay
            : EmptyDay.Replace("[]", """[{"version":"confirmed","entry":""" + snapshot + "}]");
        var handler = new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request => throw new HttpRequestException("Acknowledgement lost"),
            request =>
            {
                Assert.That(request.RequestUri!.AbsolutePath, Is.EqualTo("/rest/v1/rpc/mobile_food_diary"));
                return ScriptedHttpHandler.Json(response);
            });
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config, persistence, http);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        var store = new SupabaseNutritionStore(session,
            new NutritionOfflineStorage(persistence, storage, Config, files), network);
        var entry = System.Text.Json.Nodes.JsonNode.Parse(HistoricalEntry)!.AsObject();
        Assert.ThrowsAsync<NutritionQueuedException>(() => store.SaveEntryAsync(DiaryDate, entry, null));
        entry["kcal"] = 0;
        var pending = (await store.PendingAsync()).Single();
        Assert.That(pending.State, Is.EqualTo("Sending"));
        Assert.That(pending.Arguments["entry"]!["kcal"]!.GetValue<double>(), Is.EqualTo(3.702));
        await store.RunScheduledSyncAsync(default);
        var remaining = await store.PendingAsync();
        if (expectedState is null)
        {
            Assert.That(remaining, Is.Empty);
            Assert.That(store.SyncRevision, Is.EqualTo(1));
        }
        else
        {
            Assert.That(remaining.Single().Id, Is.EqualTo(pending.Id));
            Assert.That(remaining.Single().State, Is.EqualTo(expectedState));
            Assert.That(store.SyncRevision, Is.Zero);
        }

        Assert.That(handler.Remaining, Is.Zero);
        network.NetworkAccess = NetworkAccess.None;
        var confirmed = await store.ReadDayAsync(DiaryDate, default);
        Assert.That(confirmed.Entries, Has.Count.EqualTo(scenario == "absent" ? 0 : 1));
        if (scenario != "absent")
        {
            Assert.That(confirmed.Entries.Single().Entry["kcal"]!.GetValue<double>(),
                Is.EqualTo(scenario == "changed" ? 99 : 3.702));
        }
    }

    /// <summary>Checks that editing, moving and deleting update only confirmed cached snapshots.</summary>
    /// <returns>The completed diary workflow including disconnected reads.</returns>
    [Test]
    public async Task DiaryMutationsPreservePrecisionAndHistoricalFibreAcrossCachedDays()
    {
        using var files = new TemporaryAppFiles();
        var network = new TestConnectivity { NetworkAccess = NetworkAccess.Internet };
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        var saved = """{"status":"saved","version":"first","entry":""" + HistoricalEntry + "}";
        var edited = saved.Replace("first", "second").Replace("Oats", "Breakfast");
        var moved = edited.Replace("saved", "moved").Replace("second", "third").Replace("06-15", "06-16");
        var handler = new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request => ScriptedHttpHandler.Json(EmptyDay),
            request => ScriptedHttpHandler.Json(EmptyDay.Replace("06-15", "06-16")),
            request => ScriptedHttpHandler.Json(saved),
            request => ScriptedHttpHandler.Json(edited),
            request => ScriptedHttpHandler.Json("""{"status":"conflict"}"""),
            request => ScriptedHttpHandler.Json(moved),
            request => ScriptedHttpHandler.Json("""{"status":"deleted"}"""));
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config, persistence, http);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        var store = new SupabaseNutritionStore(session,
            new NutritionOfflineStorage(persistence, storage, Config, files), network);
        var destination = DiaryDate.AddDays(1);
        await store.ReadDayAsync(DiaryDate, default);
        await store.ReadDayAsync(destination, default);
        var entry = System.Text.Json.Nodes.JsonNode.Parse(HistoricalEntry)!.AsObject();
        var first = await store.SaveEntryAsync(DiaryDate, entry, null);
        entry["name"] = "Breakfast";
        var second = await store.SaveEntryAsync(DiaryDate, entry, first.Version);
        Assert.ThrowsAsync<DataStoreException>(() => store.MoveEntryAsync(DiaryDate, DiaryDate, second));
        Assert.ThrowsAsync<NutritionConflictException>(() => store.DeleteEntryAsync(DiaryDate, first));
        Assert.That(await store.PendingAsync(), Is.Empty);
        network.NetworkAccess = NetworkAccess.None;
        var current = (await store.ReadDayAsync(DiaryDate, default)).Entries.Single();
        Assert.That(current.Version, Is.EqualTo("second"));
        Assert.That(current.Entry["name"]!.ToString(), Is.EqualTo("Breakfast"));
        network.NetworkAccess = NetworkAccess.Internet;
        var transferred = await store.MoveEntryAsync(DiaryDate, destination, current);
        network.NetworkAccess = NetworkAccess.None;
        Assert.That((await store.ReadDayAsync(DiaryDate, default)).Entries, Is.Empty);
        var received = (await store.ReadDayAsync(destination, default)).Entries.Single();
        Assert.That(received.Version, Is.EqualTo("third"));
        Assert.That(received.Entry["kcal"]!.GetValue<double>(), Is.EqualTo(3.702));
        Assert.That(received.Entry.ContainsKey("fiber"), Is.True);
        Assert.That(received.Entry["fiber"], Is.Null);
        network.NetworkAccess = NetworkAccess.Internet;
        await store.DeleteEntryAsync(destination, transferred);
        network.NetworkAccess = NetworkAccess.None;
        Assert.That((await store.ReadDayAsync(destination, default)).Entries, Is.Empty);
        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Checks that private queues and purgeable caches remain scoped to both project and account.</summary>
    /// <param name="document">The nutrition document to store.</param>
    /// <param name="durable">Whether the document must survive cache cleanup.</param>
    /// <returns>The completed isolation and recovery check.</returns>
    [TestCase("pending.json", true)]
    [TestCase("mobile_food_diary-2026-06-15.json", true)]
    [TestCase("recipes.json", false)]
    public async Task PrivateDocumentsRejectMissingKeysAndIncompleteWrites(string document, bool durable)
    {
        using var files = new TemporaryAppFiles();
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        var original = new NutritionOfflineStorage(persistence, storage, Config, files);
        var otherConfig = SupabaseConfiguration.Parse("https://other.invalid", "sb_publishable_example");
        var other = new NutritionOfflineStorage(new SupabaseSessionStorage(storage, otherConfig), storage, otherConfig,
            files);
        await original.WriteAsync("first", document, "private diary");
        Assert.That(await original.ReadAsync<string>("second", document), Is.Null);
        Assert.That(await other.ReadAsync<string>("first", document), Is.Null);
        var root = durable ? files.AppDataDirectory : files.CacheDirectory;
        var path = Directory.EnumerateFiles(root, document, SearchOption.AllDirectories).Single();
        var saved = await File.ReadAllBytesAsync(path);
        Assert.That(System.Text.Encoding.UTF8.GetString(saved), Does.Not.Contain("private diary"));
        await File.WriteAllBytesAsync(path, saved[..10]);
        Assert.ThrowsAsync<System.Security.Cryptography.CryptographicException>(() =>
            original.ReadAsync<string>("first", document));
        await File.WriteAllBytesAsync(path, saved);
        Assert.That(await original.ReadAsync<string>("first", document), Is.EqualTo("private diary"));
        storage.RemoveAll();
        Assert.ThrowsAsync<System.Security.Cryptography.CryptographicException>(() =>
            original.ReadAsync<string>("first", document));
        Assert.That(await File.ReadAllBytesAsync(path), Is.EqualTo(saved));
    }

    /// <summary>Checks the actual authenticated request after a queued measurement is persisted and replayed.</summary>
    /// <returns>The completed offline registration and wire payload check.</returns>
    [Test]
    public async Task ReplayedDiaryRequestPreservesTinyValuesAndIntegerIdentifiers()
    {
        using var files = new TemporaryAppFiles();
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        var network = new TestConnectivity();
        var handler = new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request => ScriptedHttpHandler.Json("""{"status":"saved","version":"v1","entry":""" + HistoricalEntry +
                                                "}"));
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config, persistence, http);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        var store = new SupabaseNutritionStore(session,
            new NutritionOfflineStorage(persistence, storage, Config, files), network);
        var entry = System.Text.Json.Nodes.JsonNode.Parse(HistoricalEntry)!.AsObject();
        entry["protein"] = 1e-40;
        entry["carbs"] = 1.234567890123456e-25;
        entry["foodId"] = 9007199254740993L;
        Assert.ThrowsAsync<NutritionQueuedException>(() => store.SaveEntryAsync(DiaryDate, entry, null));
        var pending = (await store.PendingAsync()).Single();
        Assert.That(pending.Arguments["entry"]!["foodId"]!.GetValue<long>(), Is.EqualTo(9007199254740993L));
        network.NetworkAccess = NetworkAccess.Internet;
        await store.RunScheduledSyncAsync(default);
        using var payload = System.Text.Json.JsonDocument.Parse(handler.RpcBodies.Single());
        var sent = payload.RootElement.GetProperty("entry");
        Assert.That(sent.GetProperty("protein").GetDouble(), Is.EqualTo(1e-40));
        Assert.That(sent.GetProperty("carbs").GetDouble(), Is.EqualTo(1.234567890123456e-25));
        Assert.That(sent.GetProperty("kcal").GetDouble(), Is.EqualTo(3.702));
        Assert.That(sent.GetProperty("foodId").GetInt64(), Is.EqualTo(9007199254740993L));
        Assert.That(await store.PendingAsync(), Is.Empty);
    }

    /// <summary>Checks that offline settings reflect the confirmed version after a save and never cross accounts.</summary>
    /// <returns>The completed cached settings and account isolation check.</returns>
    [Test]
    public async Task CachedSettingsRequireTheSameSignedInAccount()
    {
        using var files = new TemporaryAppFiles();
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        var network = new TestConnectivity { NetworkAccess = NetworkAccess.Internet };
        const string settings = """{"status":"ok","date":"2026-06-15","profile":{"weight":80},"version":"initial"}""";
        var saved = settings.Replace("\"ok\"", "\"saved\"").Replace("initial", "updated").Replace("80", "82");
        var handler = new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request => ScriptedHttpHandler.Json(settings), request => ScriptedHttpHandler.Json(saved),
            request => throw new HttpRequestException("offline"),
            request => new HttpResponseMessage(System.Net.HttpStatusCode.NoContent),
            request => ScriptedHttpHandler.Json(SignedIn.Replace("11111111-", "22222222-")
                .Replace("owner@", "other@")));
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config, persistence, http);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        var store = new SupabaseNutritionStore(session,
            new NutritionOfflineStorage(persistence, storage, Config, files), network);
        var before = await store.ReadSettingsAsync(DiaryDate, default);
        Assert.That(before.IsCached, Is.False);
        Assert.ThrowsAsync<DataStoreException>(() => store.SaveSettingsAsync(DiaryDate,
            new(82, 70, 180, 30, "male", true, false, 0, 0, 100, 2, 30), before.Version));
        Assert.That(await store.PendingAsync(), Is.Empty);
        var result = await store.SaveSettingsAsync(DiaryDate,
            new(82, 70, 180, 30, "male", true, false, 0, 0, null, 2, 30), before.Version);
        Assert.That(result.Version, Is.EqualTo("updated"));
        var fallback = await store.ReadSettingsAsync(DiaryDate, default);
        Assert.That(fallback.IsCached, Is.True);
        Assert.That(fallback.Profile["weight"]!.GetValue<int>(), Is.EqualTo(82));
        Assert.That(fallback.Version, Is.EqualTo("updated"));
        await session.SignOutAsync();
        await session.SignInAsync("other@example.invalid", "fake-password");
        network.NetworkAccess = NetworkAccess.None;
        Assert.ThrowsAsync<DataStoreException>(() => store.ReadSettingsAsync(DiaryDate, default));
        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Retains uncertain registrations until a read confirms the original snapshot.</summary>
    /// <param name="response">Incomplete, malformed or unrelated reply to an accepted request.</param>
    /// <returns>The completed journal recovery check.</returns>
    [TestCase("")]
    [TestCase("{")]
    [TestCase("[]")]
    [TestCase("{}")]
    [TestCase("""{"status":false}""")]
    [TestCase("""{"status":"saved"}""")]
    [TestCase("""{"status":"saved","entry":{"id":"other","date":"2026-06-15"},"version":"v2"}""")]
    [TestCase("""{"status":"saved","entry":{"id":"meal-1","date":"2026-06-16"},"version":"v2"}""")]
    [TestCase("""{"status":"saved","entry":{"id":"meal-1","date":"2026-06-15"},"version":""}""")]
    public async Task UnconfirmedRegistrationReconcilesWithoutAnotherCreate(string response)
    {
        using var files = new TemporaryAppFiles();
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        var network = new TestConnectivity { NetworkAccess = NetworkAccess.Internet };
        var confirmed = EmptyDay.Replace("[]", """[{"version":"confirmed","entry":""" + HistoricalEntry + "}]");
        var handler = new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request => ScriptedHttpHandler.Json(response),
            request => ScriptedHttpHandler.Json(confirmed));
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config, persistence, http);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        var store = new SupabaseNutritionStore(session,
            new NutritionOfflineStorage(persistence, storage, Config, files), network);
        var entry = System.Text.Json.Nodes.JsonNode.Parse(HistoricalEntry)!.AsObject();
        Assert.ThrowsAsync<NutritionQueuedException>(() => store.SaveEntryAsync(DiaryDate, entry, null));
        Assert.That((await store.PendingAsync()).Single().State, Is.EqualTo("Sending"));
        Assert.That(store.SyncRevision, Is.Zero);
        await store.RunScheduledSyncAsync(default);
        Assert.That(await store.PendingAsync(), Is.Empty);
        Assert.That(store.SyncRevision, Is.EqualTo(1));
        Assert.That(handler.RpcBodies, Has.Count.EqualTo(2));
        using var reconciliation = System.Text.Json.JsonDocument.Parse(handler.RpcBodies.Last());
        Assert.That(reconciliation.RootElement.TryGetProperty("entry", out _), Is.False);
        network.NetworkAccess = NetworkAccess.None;
        var cached = (await store.ReadDayAsync(DiaryDate, default)).Entries.Single();
        Assert.That(System.Text.Json.Nodes.JsonNode.DeepEquals(cached.Entry, entry), Is.True);
    }

    /// <summary>Checks that replay retains an unconfirmed flag change and resends its original concurrency data.</summary>
    /// <returns>The completed rejected acknowledgement and successful retry.</returns>
    [Test]
    public async Task WrongFlagConfirmationCannotReplaceCachedDay()
    {
        using var files = new TemporaryAppFiles();
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        var network = new TestConnectivity { NetworkAccess = NetworkAccess.Internet };
        var handler = new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request => ScriptedHttpHandler.Json(EmptyDay),
            request => ScriptedHttpHandler.Json("""{"status":"saved","sickDay":true,"cheatDay":true}"""),
            request => ScriptedHttpHandler.Json(FlagsSaved));
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config, persistence, http);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        var store = new SupabaseNutritionStore(session,
            new NutritionOfflineStorage(persistence, storage, Config, files), network);
        var original = await store.ReadDayAsync(DiaryDate, default);
        network.NetworkAccess = NetworkAccess.None;
        Assert.ThrowsAsync<NutritionQueuedException>(() => store.SaveFlagsAsync(DiaryDate, original, true, false));
        var pending = (await store.PendingAsync()).Single();
        network.NetworkAccess = NetworkAccess.Internet;
        await store.RunScheduledSyncAsync(default);
        Assert.That((await store.PendingAsync()).Single().Id, Is.EqualTo(pending.Id));
        Assert.That(store.SyncRevision, Is.Zero);
        network.NetworkAccess = NetworkAccess.None;
        var unchanged = await store.ReadDayAsync(DiaryDate, default);
        Assert.That(unchanged.SickDay, Is.False);
        Assert.That(unchanged.CheatDay, Is.False);
        network.NetworkAccess = NetworkAccess.Internet;
        await store.RunScheduledSyncAsync(default);
        Assert.That(await store.PendingAsync(), Is.Empty);
        Assert.That(store.SyncRevision, Is.EqualTo(1));
        Assert.That(handler.RpcBodies[2], Is.EqualTo(handler.RpcBodies[1]));
        network.NetworkAccess = NetworkAccess.None;
        var saved = await store.ReadDayAsync(DiaryDate, default);
        Assert.That(saved.SickDay, Is.True);
        Assert.That(saved.CheatDay, Is.False);
    }

    /// <summary>Checks that only confirmed calendar writes update existing cached dates, including an explicit empty calendar.</summary>
    /// <returns>The completed read, stale update and removal workflow.</returns>
    [Test]
    public async Task CalendarEditsRefreshExistingDiaryCopiesOnlyAfterConfirmation()
    {
        using var files = new TemporaryAppFiles();
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        var network = new TestConnectivity { NetworkAccess = NetworkAccess.Internet };
        var handler = new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request => ScriptedHttpHandler.Json(EmptyDay),
            request => ScriptedHttpHandler.Json("""{"status":"ok","version":"initial","dates":["06-15"]}"""),
            request => ScriptedHttpHandler.Json("""{"status":"conflict"}"""),
            request => ScriptedHttpHandler.Json("""{"status":"ok","version":"removed","dates":[]}"""));
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config, persistence, http);
        var store = new SupabaseNutritionStore(session,
            new NutritionOfflineStorage(persistence, storage, Config, files), network);
        Assert.ThrowsAsync<DataStoreException>(() => store.BreaksAsync("", []));
        await session.SignInAsync("owner@example.invalid", "fake-password");
        await store.ReadDayAsync(DiaryDate, default);
        var original = await store.BreaksAsync("", []);
        Assert.That(original.Dates, Is.EqualTo(new[] { "06-15" }));
        Assert.ThrowsAsync<NutritionConflictException>(() => store.BreaksAsync("stale", []));
        Assert.That(store.SyncRevision, Is.Zero);
        network.NetworkAccess = NetworkAccess.None;
        Assert.That((await store.ReadDayAsync(DiaryDate, default)).BreakDates, Is.EqualTo(new[] { "06-15" }));
        network.NetworkAccess = NetworkAccess.Internet;
        var updated = await store.BreaksAsync(original.Version, []);
        Assert.That(updated.Version, Is.EqualTo("removed"));
        Assert.That(store.SyncRevision, Is.EqualTo(1));
        network.NetworkAccess = NetworkAccess.None;
        Assert.That((await store.ReadDayAsync(DiaryDate, default)).BreakDates, Is.Empty);
        using var requestBody = System.Text.Json.JsonDocument.Parse(handler.RpcBodies.Last());
        Assert.That(requestBody.RootElement.GetProperty("expected_version").GetString(), Is.EqualTo("initial"));
        Assert.That(requestBody.RootElement.GetProperty("replacement").GetArrayLength(), Is.Zero);
    }

    /// <summary>Prevents an online diary response from reaching a signed-out view.</summary>
    /// <returns>The completed read with credentials removed during transport.</returns>
    [Test]
    public async Task SignOutDuringOnlineDiaryReadRejectsThePreviousAccountsResponse()
    {
        using var files = new TemporaryAppFiles();
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        var handler = new ScriptedHttpHandler(
            request => ScriptedHttpHandler.Json(SignedIn),
            request =>
            {
                storage.RemoveAll();
                return ScriptedHttpHandler.Json(EmptyDay);
            });
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config, persistence, http);
        var offline = new NutritionOfflineStorage(persistence, storage, Config, files);
        var network = new TestConnectivity { NetworkAccess = NetworkAccess.Internet };
        var store = new SupabaseNutritionStore(session, offline, network);
        await session.SignInAsync("owner@example.invalid", "fake-password");

        var failure = Assert.ThrowsAsync<DataStoreException>(() => store.ReadDayAsync(DiaryDate, default));
        Assert.That(failure!.Message, Does.Contain("Account changed"));
        Assert.That(handler.Remaining, Is.Zero);
        Assert.That(await offline.AccountAsync(), Is.Null);
    }
}
