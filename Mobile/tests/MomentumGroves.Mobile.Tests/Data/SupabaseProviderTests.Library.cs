using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Data.Supabase;
using MomentumGroves.Mobile.DTO;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Models;
using MomentumGroves.Mobile.ViewModels;
using MomentumGroves.Mobile.Infrastructure.Supabase;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.Service.Supabase;
using MomentumGroves.Mobile.Tests.Infrastructure;

namespace MomentumGroves.Mobile.Tests.Data;

public partial class SupabaseProviderTests
{
    /// <summary>Checks list and search cards before any detail tap, including cached reads and missing sources.</summary>
    /// <param name="search">Whether to use wrapped library search hits.</param>
    /// <returns>Completion of the online and offline browser checks.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ServingCardsCalculateSavedPortionsFromDistinctSources(bool search)
    {
        string[] definitions =
        [
            """{"id":11,"name":"Cup","weight":125,"foodId":4,"unit":"ml","sourceName":"Milk"}""",
            """{"id":12,"name":"Scoop","weight":25,"foodId":2,"unit":"g","sourceName":"Oats"}""",
            """{"id":13,"name":"Bowl","weight":75,"recipeId":9,"unit":"g","sourceName":"Soup"}""",
            """{"id":14,"name":"Small bowl","weight":30,"recipeId":9,"unit":"g","sourceName":"Soup"}""",
            """{"id":15,"name":"Missing","weight":30,"recipeId":8,"unit":"g","sourceName":null}""",
            """{"id":16,"name":"Changed unit","weight":100,"foodId":4,"unit":"g","sourceName":"Milk"}"""
        ];
        var rows = definitions.Select((row, index) => search
            ? $$"""{"id":{{index + 11}},"name":"Match","source":{{row}}}"""
            : row);
        var listing = """{"status":"ok","items":[""" + string.Join(",", rows) + "]}";
        const string foods = """
            [{"id":2,"name":"Oats","unit":"g","kcal":93.125,"protein":8,"carbs":40,"fat":4,"fiber":6},
             {"id":4,"name":"Milk","unit":"ml","kcal":42,"protein":4,"carbs":8,"fat":0,"fiber":null}]
            """;
        const string recipe = """
            {"status":"ok","items":[{"id":9,"name":"Soup","finishedWeight":300,"ingredients":[
              {"name":"Peas","unit":"g","amount":200,"kcal":80,"protein":6,"carbs":10,"fat":2,"fiber":4},
              {"name":"Stock","unit":"ml","amount":100,"kcal":20,"protein":0,"carbs":4,"fat":0,"fiber":0}]}]}
            """;
        using var files = new TemporaryAppFiles();
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        var network = new TestConnectivity { NetworkAccess = NetworkAccess.Internet };
        var handler = new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(SignedIn),
            _ => ScriptedHttpHandler.Json(listing), _ => ScriptedHttpHandler.Json(foods),
            _ => ScriptedHttpHandler.Json(recipe));
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config, persistence, http);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        foreach (var offline in new[] { false, true })
        {
            network.NetworkAccess = offline ? NetworkAccess.None : NetworkAccess.Internet;
            var store = new SupabaseNutritionStore(session, new NutritionOfflineStorage(persistence, storage, Config, files), network);
            var model = new NutritionLibraryViewModel(store, NutritionLibraryKind.Servings, new SupabaseFoodStore(session), new(true));
            model.Reset(search ? "Cup" : "");
            await model.PrepareBrowserPageAsync(default);
            var cards = model.TakeBrowserPage();
            Assert.That(cards.Select(card => card.Id), Is.EqualTo(new long[] { 11, 12, 13, 14, 15, 16 }));
            var values = cards.Select(card => NutritionLibraryViewModel.DescribeSource(card.Source).Values).ToArray();
            Assert.That(values[0], Is.EqualTo(new Nutrients(52.5, 5, 10, 0, null)));
            Assert.That(values[1], Is.EqualTo(new Nutrients(23.28125, 2, 10, 1, 1.5)));
            Assert.That(values[2], Is.EqualTo(new Nutrients(45, 3, 6, 1, 2)));
            Assert.That(values[3]!.Kcal, Is.EqualTo(18));
            Assert.That(values[4], Is.Null);
            Assert.That(values[5], Is.Null);
            Assert.That(model.Cached, Is.EqualTo(offline));
            Assert.That(model.HasMore, Is.False);
        }

        Assert.That(handler.RpcBodies, Has.Count.EqualTo(3));
        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Defers later source reads and retains a saved row when only its summary is cached.</summary>
    /// <returns>Completion of two display pages from a single provider page.</returns>
    [Test]
    public async Task ServingCardsResolveOnlyVisibleSourcesAndKeepUncachedPortionsUnknown()
    {
        var items = Enumerable.Range(1, 11).Select(id => new
        {
            id, name = $"Portion {id}", weight = 50, foodId = id <= 10 ? 2 : 900, unit = "g", sourceName = "Oats"
        });
        var listing = System.Text.Json.JsonSerializer.Serialize(new { status = "ok", items });
        using var files = new TemporaryAppFiles();
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        var network = new TestConnectivity { NetworkAccess = NetworkAccess.Internet };
        var handler = new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(SignedIn),
            _ => ScriptedHttpHandler.Json(listing),
            _ => ScriptedHttpHandler.Json("""[{"id":2,"name":"Oats","unit":"g","kcal":80,"protein":6,"carbs":4,"fat":2}]"""));
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config, persistence, http);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        var store = new SupabaseNutritionStore(session, new NutritionOfflineStorage(persistence, storage, Config, files), network);
        var model = new NutritionLibraryViewModel(store, NutritionLibraryKind.Servings, new SupabaseFoodStore(session), new(true));
        await model.PrepareBrowserPageAsync(default);
        var first = model.TakeBrowserPage();
        Assert.That(first, Has.Length.EqualTo(10));
        Assert.That(first.Select(card => NutritionLibraryViewModel.DescribeSource(card.Source).Values),
            Is.All.EqualTo(new Nutrients(40, 3, 2, 1, null)));
        Assert.That(model.HasMore, Is.True);
        Assert.That(model.Cached, Is.False);
        network.NetworkAccess = NetworkAccess.None;
        await model.PrepareBrowserPageAsync(default);
        var last = model.TakeBrowserPage().Single();
        Assert.That(last.Id, Is.EqualTo(11));
        Assert.That(NutritionLibraryViewModel.DescribeSource(last.Source).Values, Is.Null);
        Assert.That(model.Cached, Is.True);
        Assert.That(model.HasMore, Is.False);
        Assert.ThrowsAsync<DataStoreException>(() => store.ReadFoodsAsync(899, default));
        Assert.That(handler.RpcBodies, Has.Count.EqualTo(2));
    }

    /// <summary>Verifies stable identities and complete ordering across a full cursor page and a short page.</summary>
    /// <returns>The completed read of 101 distinct cloud foods.</returns>
    [Test]
    public async Task FoodCursorResumesAtLastRowWithoutNarrowingIdentifiers()
    {
        const long start = 4294967296;
        var firstPage = Enumerable.Range(0, 100).Select(index => new { id = start + index, name = $"Food {index}", unit = "g" });
        var handler = new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request => ScriptedHttpHandler.Json(System.Text.Json.JsonSerializer.Serialize(firstPage)),
            request => ScriptedHttpHandler.Json("""[{"id":4294967396,"name":"Last","unit":"ml"}]"""));
        using var http = new HttpClient(handler);
        var store = new SupabaseFoodStore(await SignInAsync(http));
        var foods = await store.GetFoodsAsync();
        Assert.That(foods.Select(food => food.CloudId), Is.EqualTo(Enumerable.Range(0, 101).Select(index => start + index)));
        Assert.That(foods.Select(food => food.Id), Is.Unique);
        using var continuation = System.Text.Json.JsonDocument.Parse(handler.RpcBodies.Last());
        Assert.That(continuation.RootElement.GetProperty("after_id").GetInt64(), Is.EqualTo(start + 99));
        Assert.That(foods.Last().Unit, Is.EqualTo("ml"));
        Assert.That(foods.Last().Fiber, Is.Null);
        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Checks actionable errors for rejected food changes without accepting a new version.</summary>
    /// <param name="status">Server business outcome.</param>
    /// <param name="message">Information required for the user to recover.</param>
    /// <returns>The completed rejection check.</returns>
    [TestCase("duplicate", "already exists")]
    [TestCase("invalid", "unit")]
    [TestCase("conflict", "Refresh")]
    [TestCase("in_use", "recipe")]
    [TestCase("unexpected", "could not complete")]
    public async Task RejectedCloudFoodMutationPreservesIdentity(string status, string message)
    {
        var handler = new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request => ScriptedHttpHandler.Json(System.Text.Json.JsonSerializer.Serialize(new { status })));
        using var http = new HttpClient(handler);
        var store = new SupabaseFoodStore(await SignInAsync(http));
        var food = new FoodDto { CloudId = 12, CloudVersion = "first", Name = "Soup" };
        var error = status == "in_use"
            ? Assert.ThrowsAsync<DataStoreException>(() => store.DeleteAsync(food))
            : Assert.ThrowsAsync<DataStoreException>(() => store.SaveAsync(food));
        Assert.That(error!.Message, Does.Contain(message));
        Assert.That(food.CloudVersion, Is.EqualTo("first"));
        Assert.That(food.CloudId, Is.EqualTo(12));
        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Prevents an acknowledged create from being repeated when the follow-up read is unusable.</summary>
    /// <param name="response">Unreadable page or a page missing the confirmed row.</param>
    /// <returns>The completed save and failed reload.</returns>
    [TestCase("malformed")]
    [TestCase("[]")]
    [TestCase("""[{"id":13,"name":"Other","unit":"g"}]""")]
    public async Task AcknowledgedFoodRetainsIdWhenRefreshFails(string response)
    {
        var handler = new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request => ScriptedHttpHandler.Json("""{"status":"saved","id":12}"""),
            request => ScriptedHttpHandler.Json(response));
        using var http = new HttpClient(handler);
        var store = new SupabaseFoodStore(await SignInAsync(http));
        var food = new FoodDto { Name = "Soup" };
        Assert.That(await store.SaveAsync(food), Is.Null);
        Assert.That(food.CloudId, Is.EqualTo(12));
        Assert.That(food.CloudVersion, Is.Null);
        Assert.That(food.Fiber, Is.Zero);
        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Ensures a serving requires the original account, a confirmed source and a positive acknowledgement.</summary>
    /// <returns>The completed rejection and retry workflow.</returns>
    [Test]
    public async Task CloudServingRequiresConfirmedSourceAndAcknowledgement()
    {
        var handler = new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request => ScriptedHttpHandler.Json("""{"status":"saved","id":0}"""),
            request => ScriptedHttpHandler.Json("""{"status":"saved","id":42}"""));
        using var http = new HttpClient(handler);
        var store = new SupabaseFoodStore(await SignInAsync(http));
        var food = new FoodDto { Name = "Oats" };
        var serving = new ServingRequest(Guid.NewGuid(), "Bowl", 50);
        var account = await store.ServingAccountAsync(default);
        Assert.ThrowsAsync<DataStoreException>(() => store.CreateServingAsync(food, serving, account));
        food.CloudId = 7;
        Assert.ThrowsAsync<DataStoreException>(() => store.CreateServingAsync(food, serving, account));
        food.CloudVersion = "confirmed";
        Assert.ThrowsAsync<DataStoreException>(() => store.CreateServingAsync(food, serving, "another-account"));
        Assert.That(handler.Remaining, Is.EqualTo(2));
        var error = Assert.ThrowsAsync<DataStoreException>(() => store.CreateServingAsync(food, serving, account));
        Assert.That(error!.Message, Does.Contain("not confirmed"));
        await store.CreateServingAsync(food, serving, account);
        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Verifies the manual serving form retains the reviewed source and retry identity across server rejection.</summary>
    /// <param name="status">HTTP error returned by the serving endpoint.</param>
    /// <param name="body">An untrusted provider response.</param>
    /// <param name="hint">The safe recovery information visible to the user.</param>
    /// <returns>The rejected save, explicit retry and duplicate-save check.</returns>
    [TestCase(404, """{"code":"PGRST202","details":"private"}""", "PGRST202")]
    [TestCase(300, """{"code":"PGRST203","details":"private"}""", "PGRST203")]
    [TestCase(400, """{"code":"42702","message":"private"}""", "42702")]
    [TestCase(409, """{"code":"23505","details":"private"}""", "23505")]
    [TestCase(409, """{"code":"23503","details":"private"}""", "23503")]
    [TestCase(400, """{"code":"23514","details":"private"}""", "23514")]
    [TestCase(400, """{"code":"22003","details":"private"}""", "entered values")]
    [TestCase(400, """{"code":"PGRST204","hint":"private"}""", "schema")]
    [TestCase(400, """{"code":{"private":true}}""", "HTTP 400")]
    [TestCase(400, """["private"]""", "HTTP 400")]
    [TestCase(400, """{"message":"private"}""", "HTTP 400")]
    [TestCase(400, """{"code":"private"}""", "HTTP 400")]
    [TestCase(404, "private", "HTTP 404")]
    [TestCase(401, """{"code":"PGRST202"}""", "session")]
    [TestCase(403, """{"code":"PGRST202"}""", "cannot access")]
    public async Task ManualServingRetainsDraftAndRequestAfterRejection(int status, string body, string hint)
    {
        const string foods = """
            [{"id":9007199254740993,"name":"Milk","unit":"ml","kcal":1.234,"protein":1,"carbs":0,"fat":0,"fiber":null,"version":"reviewed"}]
            """;
        var handler = new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request => ScriptedHttpHandler.Json(foods),
            request =>
            {
                Assert.That(request.RequestUri!.AbsolutePath, Is.EqualTo("/rest/v1/rpc/mobile_create_serving"));
                var response = ScriptedHttpHandler.Json(body);
                response.StatusCode = (System.Net.HttpStatusCode)status;
                return response;
            },
            request => ScriptedHttpHandler.Json("""{"status":"saved","id":42}"""));
        using var http = new HttpClient(handler);
        var session = await SignInAsync(http);
        var model = new ServingCreationViewModel(new SupabaseFoodStore(session), new(true));
        await model.LoadAsync(default);
        var food = model.Sources.Single();
        model.Selected = food;

        var rejection = Assert.ThrowsAsync<DataStoreException>(() => model.SaveAsync(" Cup ", 125.125));
        Assert.That(rejection!.Message, Does.Contain(hint).And.Not.Contain("private"));
        Assert.That(model.Saved, Is.False);
        Assert.That(model.Selected, Is.SameAs(food));
        Assert.That(handler.Remaining, Is.EqualTo(1));
        Assert.That(await session.AccountAsync(), Is.EqualTo("owner@example.invalid"));
        using var sent = System.Text.Json.JsonDocument.Parse(handler.RpcBodies.Last());
        var arguments = sent.RootElement;
        Assert.That(arguments.GetProperty("request_id").GetGuid(), Is.Not.EqualTo(Guid.Empty));
        Assert.That(arguments.GetProperty("source_id").GetInt64(), Is.EqualTo(9007199254740993L));
        Assert.That(arguments.GetProperty("expected_version").GetString(), Is.EqualTo("reviewed"));
        Assert.That(arguments.GetProperty("serving_name").GetString(), Is.EqualTo("Cup"));
        Assert.That(arguments.GetProperty("grams").GetDouble(), Is.EqualTo(125.125));

        await model.SaveAsync("Cup", 125.125);
        Assert.That(model.Saved, Is.True);
        await model.SaveAsync("Cup", 125.125);
        Assert.That(handler.RpcBodies, Has.Count.EqualTo(3));
        Assert.That(handler.RpcBodies[2], Is.EqualTo(handler.RpcBodies[1]));
        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Checks descending cursor boundaries, including a full terminal batch and a final drink.</summary>
    /// <param name="extra">Whether one more result exists beyond the provider limit.</param>
    /// <returns>The completed browse, reset and offline search check.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task BrowserAtCloudBatchBoundaryKeepsDescendingCreationOrder(bool extra)
    {
        using var files = new TemporaryAppFiles();
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        var network = new TestConnectivity { NetworkAccess = NetworkAccess.Internet };
        var batches = Enumerable.Range(0, 4).Select(batch =>
        {
            var items = Enumerable.Range(0, 25).Select(index => 101 - batch * 25 - index)
                .Select(id => new { id, name = $"Food {id}", source = new { id, name = $"Food {id}", unit = "g" } });
            int? nextAfterId = batch < 3 || extra ? 77 - batch * 25 : null;
            return System.Text.Json.JsonSerializer.Serialize(new { status = "ok", items, nextAfterId });
        }).ToArray();
        const string search = """
            {"status":"ok","items":[{"id":99,"name":"Food 99","source":{"id":99,"name":"Food 99","unit":"g","kcal":1.234}}]}
            """;
        var steps = new List<Func<HttpRequestMessage, HttpResponseMessage>> { _ => ScriptedHttpHandler.Json(SignedIn) };
        foreach (var batch in batches)
        {
            steps.Add(_ => ScriptedHttpHandler.Json(batch));
        }

        if (extra)
        {
            steps.Add(_ => ScriptedHttpHandler.Json("""
                {"status":"ok","items":[{"id":1,"name":"Last","source":{"id":1,"name":"Last","unit":"ml"}}]}
                """));
        }

        steps.Add(_ => ScriptedHttpHandler.Json(search));
        steps.Add(_ => ScriptedHttpHandler.Json("""[{"id":100,"name":"Next","unit":"g"}]"""));
        var handler = new ScriptedHttpHandler(steps.ToArray());
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config, persistence, http);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        var store = new SupabaseNutritionStore(session, new NutritionOfflineStorage(persistence, storage, Config, files), network);
        var model = new NutritionLibraryViewModel(store, NutritionLibraryKind.Foods, new SupabaseFoodStore(session), new(true));
        for (var page = 0; page < 10; page++)
        {
            await model.PrepareBrowserPageAsync(default);
            Assert.That(model.HasFullBrowserPage, Is.True);
            Assert.That(model.TakeBrowserPage().Select(row => row.Id), Is.EqualTo(Enumerable.Range(92 - page * 10, 10).Reverse()));
        }

        Assert.That(model.HasMore, Is.EqualTo(extra));
        if (extra)
        {
            await model.PrepareBrowserPageAsync(default);
            Assert.That(model.TakeBrowserPage().Single().Id, Is.EqualTo(1));
            Assert.That(model.HasMore, Is.False);
        }

        var requests = handler.RpcBodies.Select(body => System.Text.Json.Nodes.JsonNode.Parse(body)!).ToArray();
        Assert.That(requests.Select(body => body["library"]!.ToString()), Is.All.EqualTo("foods_newest"));
        Assert.That(requests.Select(body => body["after_id"]!.GetValue<long>()),
            Is.EqualTo(extra ? new long[] { 0, 77, 52, 27, 2 } : new long[] { 0, 77, 52, 27 }));
        model.Reset("  Food 99 ");
        Assert.That(model.NextCursor, Is.Null);
        await model.PrepareBrowserPageAsync(default);
        var hit = model.TakeBrowserPage().Single();
        Assert.That(hit.Name, Is.EqualTo("Food 99"));
        Assert.That(((NutritionFood)hit.Source).Kcal, Is.EqualTo(1.234));
        Assert.That(await model.ReadIntakeAsync(hit, default), Is.Null);
        network.NetworkAccess = NetworkAccess.None;
        model.Reset("Food 99");
        await model.PrepareBrowserPageAsync(default);
        Assert.That(model.Cached, Is.True);
        Assert.That(model.TakeBrowserPage().Single().Source, Is.EqualTo(hit.Source));
        var intake = new NutritionLibraryViewModel(store, NutritionLibraryKind.Foods, new SupabaseFoodStore(session), new(true));
        intake.Reset("Food 99");
        Assert.ThrowsAsync<DataStoreException>(() => intake.ReadAsync(default));
        model.Reset("different");
        Assert.ThrowsAsync<DataStoreException>(() => model.PrepareBrowserPageAsync(default));
        Assert.That(model.Loaded, Is.False);
        Assert.That(model.TakeBrowserPage(), Is.Empty);
        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Reopening the browser after a barcode save starts a new descending query without buffered rows.</summary>
    /// <returns>Completion of the catalogue, authenticated save and first page assertions.</returns>
    [Test]
    public async Task ScannedDrinkLeadsCloudBrowserAfterCreation()
    {
        using var files = new TemporaryAppFiles();
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        const string product = """
            {"status":1,"product":{"product_name":"Zest","nutriments":{"energy-kcal_100ml":42}}}
            """;
        using var catalogue = new HttpClient(new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(product)));
        var scan = await new OpenFoodFactsService(catalogue).LookupAsync("12345678");
        Assert.That(scan, Is.Not.Null);
        var handler = new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(SignedIn),
            _ => ScriptedHttpHandler.Json("""
                {"status":"ok","items":[{"id":4,"name":"Apple","source":{"id":4,"name":"Apple","unit":"g"}}]}
                """),
            _ => ScriptedHttpHandler.Json("""{"status":"saved","id":9}"""),
            _ => ScriptedHttpHandler.Json("""[{"id":9,"name":"Zest","unit":"ml","kcal":42,"version":"v1"}]"""),
            _ => ScriptedHttpHandler.Json("""
                {"status":"ok","items":[
                    {"id":9,"name":"Zest","source":{"id":9,"name":"Zest","unit":"ml","kcal":42}},
                    {"id":4,"name":"Apple","source":{"id":4,"name":"Apple","unit":"g"}}]}
                """));
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config, persistence, http);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        var store = new SupabaseNutritionStore(session, new NutritionOfflineStorage(persistence, storage, Config, files),
            new TestConnectivity { NetworkAccess = NetworkAccess.Internet });
        var foods = new SupabaseFoodStore(session);
        var model = new NutritionLibraryViewModel(store, NutritionLibraryKind.Foods, foods, new(true));
        model.Reset("Apple");
        await model.PrepareBrowserPageAsync(default);
        var saved = await foods.SaveAsync(new FoodDto { Name = scan!.Name, Unit = scan.Unit, Kcal = scan.Kcal });
        model.Reset("");
        await model.PrepareBrowserPageAsync(default);
        var rows = model.TakeBrowserPage();
        Assert.That(rows.Select(row => row.Id), Is.EqualTo(new long[] { 9, 4 }));
        Assert.That(rows[0].Id, Is.EqualTo(saved!.CloudId));
        Assert.That(((NutritionFood)rows[0].Source).Unit, Is.EqualTo("ml"));
        var query = System.Text.Json.Nodes.JsonNode.Parse(handler.RpcBodies.Last())!;
        Assert.That(query["library"]!.ToString(), Is.EqualTo("foods_newest"));
        Assert.That(query["search_text"]!.ToString(), Is.Empty);
        Assert.That(query["after_id"]!.GetValue<long>(), Is.Zero);
    }

    /// <summary>Rejects invalid descending continuations without merging the offending response.</summary>
    /// <param name="cursor">A zero, repeated or ascending cursor.</param>
    /// <returns>Completion of the failed continuation and state checks.</returns>
    [TestCase(0)]
    [TestCase(7)]
    [TestCase(8)]
    public async Task FoodPageRejectsInvalidContinuation(int cursor)
    {
        using var files = new TemporaryAppFiles();
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        var badPage = System.Text.Json.JsonSerializer.Serialize(new
        {
            status = "ok", nextAfterId = cursor,
            items = new[] { new { id = 6, name = "Milk", source = new { id = 6, name = "Milk", unit = "ml" } } }
        });
        using var http = new HttpClient(new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(SignedIn),
            _ => ScriptedHttpHandler.Json("""
                {"status":"ok","items":[{"id":7,"name":"Oats","source":{"id":7,"name":"Oats","unit":"g"}}],"nextAfterId":7}
                """),
            _ => ScriptedHttpHandler.Json(badPage)));
        var session = new SupabaseSessionService(Config, persistence, http);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        var store = new SupabaseNutritionStore(session, new NutritionOfflineStorage(persistence, storage, Config, files),
            new TestConnectivity { NetworkAccess = NetworkAccess.Internet });
        var model = new NutritionLibraryViewModel(store, NutritionLibraryKind.Foods, new SupabaseFoodStore(session), new(true));
        var error = Assert.ThrowsAsync<DataStoreException>(() => model.PrepareBrowserPageAsync(default));
        Assert.That(error!.Message, Does.Contain("cursor"));
        Assert.That(model.NextCursor, Is.EqualTo(7));
        Assert.That(model.TakeBrowserPage().Single().Name, Is.EqualTo("Oats"));
    }

    /// <summary>Rejects a nonadvancing cloud cursor before another batch can be appended.</summary>
    /// <returns>The completed stalled cursor check.</returns>
    [Test]
    public async Task RepeatedRecipeCursorCannotAppendTheSameRow()
    {
        using var files = new TemporaryAppFiles();
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        const string repeated = """{"status":"ok","items":[{"id":5,"name":"Soup","finishedWeight":200}],"nextAfterId":5}""";
        using var http = new HttpClient(new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request => ScriptedHttpHandler.Json(repeated), request => ScriptedHttpHandler.Json(repeated)));
        var session = new SupabaseSessionService(Config, persistence, http);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        var store = new SupabaseNutritionStore(session, new NutritionOfflineStorage(persistence, storage, Config, files),
            new TestConnectivity { NetworkAccess = NetworkAccess.Internet });
        var model = new NutritionLibraryViewModel(store, NutritionLibraryKind.Recipes, new SupabaseFoodStore(session), new(true));
        var error = Assert.ThrowsAsync<DataStoreException>(() => model.PrepareBrowserPageAsync(default));
        Assert.That(error!.Message, Does.Contain("cursor"));
        Assert.That(model.TakeBrowserPage().Single().Name, Is.EqualTo("Soup"));
        model.Reset("");
        Assert.That(model.NextCursor, Is.Null);
        Assert.That(model.Loaded, Is.False);
    }

    /// <summary>Checks that a confirmed write without a usable row identifier cannot reload an unrelated record.</summary>
    /// <param name="identifier">Missing or non-decrementable row identifier.</param>
    /// <returns>The completed acknowledgement check.</returns>
    [TestCase(null)]
    [TestCase(long.MinValue)]
    public async Task MissingSavedFoodIdentityDoesNotReadAnotherPage(long? identifier)
    {
        var handler = new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request => ScriptedHttpHandler.Json(System.Text.Json.JsonSerializer.Serialize(new { status = "saved", id = identifier })));
        using var http = new HttpClient(handler);
        var store = new SupabaseFoodStore(await SignInAsync(http));
        var food = new FoodDto { Name = "Oats" };
        Assert.That(await store.SaveAsync(food), Is.Null);
        Assert.That(food.CloudId, Is.Null);
        Assert.That(handler.RpcBodies, Has.Count.EqualTo(1));
    }

    /// <summary>Checks cloud source resolution, including disappearance and independent volume measurements.</summary>
    /// <param name="scenario">The recipe returned after selecting a serving.</param>
    /// <returns>The completed browse and detail workflow.</returns>
    [TestCase("missing")]
    [TestCase("volume")]
    [TestCase("measured")]
    public async Task ServingRequiresCurrentGramBasedRecipe(string scenario)
    {
        const string serving = """
            {"id":22,"name":"Slice","weight":10,"unit":"g","recipeId":4,"sourceName":"Cake",
             "nutrition":{"name":"Slice","weight":10,"kcal":1.23,"unit":"g"}}
            """;
        var listing = """{"status":"ok","items":[""" + serving + "]}";
        var unit = scenario == "volume" ? "ml" : "g";
        var recipe = $$"""
            {"id":4,"name":"Cake","ingredients":[{"name":"Flour","amount":100,"unit":"{{unit}}","kcal":12.34,
            "protein":2,"carbs":0,"fat":0,"fiber":null}]}
            """;
        var detail = """{"status":"ok","items":[""" + (scenario == "missing" ? "" : recipe) + "]}";
        using var files = new TemporaryAppFiles();
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        var handler = new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request => ScriptedHttpHandler.Json(listing), request => ScriptedHttpHandler.Json(listing),
            request => ScriptedHttpHandler.Json(detail), request => ScriptedHttpHandler.Json(detail));
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config, persistence, http);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        var store = new SupabaseNutritionStore(session, new NutritionOfflineStorage(persistence, storage, Config, files),
            new TestConnectivity { NetworkAccess = NetworkAccess.Internet });
        var model = new NutritionLibraryViewModel(store, NutritionLibraryKind.Servings, new SupabaseFoodStore(session), new(true));
        await model.PrepareBrowserPageAsync(default);
        var choice = model.TakeBrowserPage().Single();
        Assert.That(choice.Name, Is.EqualTo("Slice"));
        var resolved = (NutritionServing)(await model.ReadIntakeAsync(choice, default))!;
        var source = await model.ServingSourceAsync(resolved) as NutritionRecipe;
        if (scenario == "measured")
        {
            Assert.That(source!.MealWeightInGrams, Is.EqualTo(100));
            Assert.That(resolved.Nutrition!.Kcal, Is.EqualTo(1.234).Within(1e-12));
            Assert.That(resolved.Nutrition.Fiber, Is.Null);
        }
        else
        {
            Assert.That(source?.MealWeightInGrams, Is.Null);
            Assert.That(resolved.Nutrition, Is.Null);
        }

        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Checks that library writes must acknowledge the requested row and never enter the diary queue.</summary>
    /// <param name="response">Returned row identity.</param>
    /// <returns>The completed optimistic update check.</returns>
    [TestCase(0)]
    [TestCase(8)]
    [TestCase(9)]
    public async Task LibraryChangeRequiresTheReviewedRowId(int response)
    {
        using var files = new TemporaryAppFiles();
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        var handler = new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request => ScriptedHttpHandler.Json(System.Text.Json.JsonSerializer.Serialize(new { status = "saved", id = response })));
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config, persistence, http);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        var store = new SupabaseNutritionStore(session, new NutritionOfflineStorage(persistence, storage, Config, files),
            new TestConnectivity { NetworkAccess = NetworkAccess.Internet });
        var model = new NutritionLibraryViewModel(store, NutritionLibraryKind.Servings, new SupabaseFoodStore(session), new(true));
        var requestId = Guid.NewGuid();
        var food = new NutritionFood(3, "Oats", "g", 12.34, 1, 0, 0, 0);
        var original = NutritionLibraryViewModel.PrepareServing("Bowl", 10, food) with { Id = 8 };
        var replacement = original with { Name = "Scoop" };
        if (response == 8)
        {
            await model.ManageAsync(requestId, original, replacement, food);
        }
        else
        {
            Assert.ThrowsAsync<DataStoreException>(() => model.ManageAsync(requestId, original, replacement, food));
        }

        using var body = System.Text.Json.JsonDocument.Parse(handler.RpcBodies.Single());
        Assert.That(body.RootElement.GetProperty("request_id").GetGuid(), Is.EqualTo(requestId));
        using var payload = System.Text.Json.JsonDocument.Parse(body.RootElement.GetProperty("payload").GetString()!);
        Assert.That(payload.RootElement.GetProperty("original").GetProperty("id").GetInt64(), Is.EqualTo(8));
        Assert.That(payload.RootElement.GetProperty("draft").GetProperty("name").GetString(), Is.EqualTo("Scoop"));
        Assert.That(await store.PendingAsync(), Is.Empty);
    }
}
