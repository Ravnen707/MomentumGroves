using System.Net;
using System.Text.Json;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Data.Local;
using MomentumGroves.Mobile.DTO;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.Tests.Infrastructure;
using MomentumGroves.Models;
using static MomentumGroves.Mobile.DTO.TrainingData;

namespace MomentumGroves.Mobile.Tests.Data;

public class PcSynchronizationTests
{
    /// <summary>Requires exact food and serving acknowledgements before clearing the pending batch.</summary>
    /// <returns>The asynchronous transfer and retry scenario.</returns>
    [Test]
    public async Task FoodTransferRejectsIncompleteOrDuplicateAcknowledgementsAndRetriesWithoutDataLoss()
    {
        using var files = new TemporaryAppFiles();
        var store = new LocalFoodStore(files.AppDataDirectory);
        var food = new FoodDto { Name = "Milk", Unit = "ml", Kcal = 1.234 };
        await store.SaveAsync(food);
        var serving = new ServingRequest(Guid.NewGuid(), "Cup", 125);
        await store.SaveServingAsync(food, serving);
        var preferences = new MemoryPreferences();
        var secret = Guid.NewGuid().ToString("N");
        preferences.Set("pc_sync_secret", $" {secret} ");

        using var handler = new ScriptedHttpHandler(
            request =>
            {
                Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
                Assert.That(request.RequestUri!.AbsolutePath, Is.EqualTo("/api/mobile/foods/import"));
                Assert.That(request.Headers.GetValues("X-Momentum-Sync-Key").Single(), Is.EqualTo(secret));
                return new HttpResponseMessage(HttpStatusCode.Forbidden);
            },
            request => ScriptedHttpHandler.Json(JsonSerializer.Serialize(new { acknowledgedIds = new[] { Guid.NewGuid() } })),
            request => FoodReceipt(food.Id, []),
            request => FoodReceipt(food.Id, [Guid.NewGuid()]),
            request => FoodReceipt(food.Id, [serving.Id, serving.Id]),
            request => FoodReceipt(food.Id, [serving.Id]));
        var connection = Connection(store, preferences, handler);
        var rejection = Assert.ThrowsAsync<HttpRequestException>(() => connection.TransferAsync());
        Assert.That(rejection!.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(preferences.ContainsKey("pc_sync_secret"), Is.False);
        Assert.That(await connection.GetSecretAsync(), Is.EqualTo(secret));
        Assert.ThrowsAsync<InvalidOperationException>(() => connection.TransferAsync());
        for (var attempt = 0; attempt < 3; attempt++)
        {
            Assert.ThrowsAsync<DataStoreException>(() => connection.TransferAsync());
            var pending = (await store.GetFoodsAsync()).Single();
            Assert.That(pending.Kcal, Is.EqualTo(1.234));
            Assert.That(pending.Servings!.Single().Id, Is.EqualTo(serving.Id));
        }

        Assert.That(await connection.TransferAsync(), Is.EqualTo((1, 1, 0)));
        Assert.That(await new LocalFoodStore(files.AppDataDirectory).GetFoodsAsync(), Is.Empty);
        Assert.That(await connection.TransferAsync(), Is.EqualTo((0, 0, 0)));
        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Finishes the dispatched batch on cancellation and retries only the unsent food.</summary>
    /// <returns>The persisted batch boundary and subsequent recovery check.</returns>
    [Test]
    public async Task CancellationBetweenFoodBatchesRetainsOnlyUnsentRecords()
    {
        using var files = new TemporaryAppFiles();
        var store = new LocalFoodStore(files.AppDataDirectory);
        var foods = Enumerable.Range(1, 101).Select(index => new FoodDto
        {
            Name = $"Food {index}", Unit = "g", Kcal = 1.234, Fiber = 0
        }).ToArray();
        await File.WriteAllTextAsync(Path.Combine(files.AppDataDirectory, "foods.json"), JsonSerializer.Serialize(foods));
        using var cancellation = new CancellationTokenSource();
        var firstIds = foods.Take(100).Select(food => food.Id).ToArray();
        using var handler = new ScriptedHttpHandler(
            request =>
            {
                cancellation.Cancel();
                return ScriptedHttpHandler.Json(JsonSerializer.Serialize(new { imported = 100, acknowledgedIds = firstIds }));
            },
            request => FoodReceipt(foods.Last().Id, []));
        var connection = Connection(store, new MemoryPreferences(), handler);
        await connection.SaveSecretAsync(Guid.NewGuid().ToString("N"));

        Assert.ThrowsAsync<OperationCanceledException>(() => connection.TransferAsync(cancellation.Token));
        Assert.That(handler.Remaining, Is.EqualTo(1));
        using var first = JsonDocument.Parse(handler.FoodImports.Single());
        Assert.That(first.RootElement.EnumerateArray().Select(item => item.GetProperty("id").GetGuid()), Is.EquivalentTo(firstIds));
        Assert.That(first.RootElement[0].GetProperty("kcal").GetDouble(), Is.EqualTo(1.234));
        Assert.That((await store.GetFoodsAsync()).Single().Id, Is.EqualTo(foods.Last().Id));
        Assert.That(await connection.TransferAsync(), Is.EqualTo((1, 1, 0)));
        using var retry = JsonDocument.Parse(handler.FoodImports.Last());
        Assert.That(retry.RootElement.EnumerateArray().Single().GetProperty("id").GetGuid(), Is.EqualTo(foods.Last().Id));
        Assert.That(await store.GetFoodsAsync(), Is.Empty);
    }

    /// <summary>Prevents an incomplete or insecure configuration from transmitting pending food.</summary>
    /// <param name="address">Configured PC endpoint.</param>
    /// <param name="length">Length of the synthetic key.</param>
    /// <returns>The pending food check after refusal.</returns>
    [TestCase("http://pc.invalid", 32)]
    [TestCase("https://pc.invalid", 15)]
    public async Task InvalidConfigurationKeepsPendingFood(string address, int length)
    {
        using var files = new TemporaryAppFiles();
        using var handler = new ScriptedHttpHandler(request => new HttpResponseMessage(HttpStatusCode.Forbidden));
        var store = new LocalFoodStore(files.AppDataDirectory);
        var connection = Connection(store, new MemoryPreferences(), handler);
        connection.Address = address;
        await connection.SaveSecretAsync(new string('t', length));
        await store.SaveAsync(new FoodDto { Name = "Beans", Unit = "g" });
        Assert.ThrowsAsync<InvalidOperationException>(() => connection.TransferAsync());
        Assert.That(handler.Remaining, Is.EqualTo(1));
        Assert.That((await store.GetFoodsAsync()).Single().Name, Is.EqualTo("Beans"));
    }

    /// <summary>Checks durable edit identity, PC isolation and reconciliation after an invalid reply.</summary>
    /// <param name="status">Acknowledgement from the PC on retry.</param>
    /// <param name="conflicts">Number of unresolved edits.</param>
    /// <returns>The asynchronous reconciliation scenario.</returns>
    [TestCase("saved", 0)]
    [TestCase("conflict", 1)]
    [TestCase("missing", 1)]
    public async Task TrainingRetryPreservesOriginalBaselineAndReconcilesOnlyMatchingEdits(string status, int conflicts)
    {
        using var files = new TemporaryAppFiles();
        var programme = new Programme("p", "Strength", "", [
            new("press", "Press", null, "strength", 3, "10", 10, 0, null),
            new("run", "Run", null, "cardio", 0, null, 0, 10, null)
        ]);
        var programmes = new Programmes([new("g", "Group", [programme])]);
        var changeId = Guid.Empty;
        using var handler = new ScriptedHttpHandler(
            request =>
            {
                Assert.That(request.Method, Is.EqualTo(HttpMethod.Get));
                var response = ScriptedHttpHandler.Json(JsonSerializer.Serialize(new { programmes, results = Array.Empty<object>() }));
                response.Headers.ETag = new("\"v1\"");
                return response;
            },
            request =>
            {
                Assert.That(request.Headers.IfNoneMatch.Single().Tag, Is.EqualTo("\"v1\""));
                return new HttpResponseMessage(HttpStatusCode.NotModified);
            },
            request => TrainingReceipt(programmes, Guid.NewGuid(), "saved"),
            request => TrainingReceipt(programmes, changeId, "unexpected"),
            request =>
            {
                Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
                Assert.That(request.RequestUri!.AbsolutePath, Is.EqualTo("/api/mobile/training/sync"));
                return TrainingReceipt(programmes, changeId, status);
            });
        var connection = Connection(new LocalFoodStore(files.AppDataDirectory), new MemoryPreferences(), handler);
        await connection.SaveSecretAsync(Guid.NewGuid().ToString("N"));
        var training = new TrainingSyncService(connection, files);
        Assert.That(await training.SyncAsync(), Is.Zero);
        Assert.That(await training.SyncAsync(), Is.Zero);
        Assert.ThrowsAsync<InvalidOperationException>(() => training.SaveWeightAsync("run", 5, 0));
        Assert.ThrowsAsync<InvalidOperationException>(() => training.SaveWeightAsync("absent", 5, 0));
        Assert.That((await training.SaveWeightAsync("press", 10, 10)).Pending, Is.Empty);
        var original = (await training.SaveWeightAsync("press", 12, 10)).Pending!.Single();
        var revised = (await training.SaveWeightAsync("press", 12.5m, 12)).Pending!.Single();
        changeId = revised.ChangeId;
        Assert.That(changeId, Is.Not.EqualTo(original.ChangeId));
        Assert.That(revised.BaseKg, Is.EqualTo(10m));
        Assert.That(revised.Kg, Is.EqualTo(12.5m));

        connection.Address = "https://other.invalid";
        Assert.That((await training.ReadAsync()).Programmes, Is.Null);
        Assert.That((await training.ReadAsync()).Pending, Is.Empty);
        connection.Address = "https://pc.invalid";
        Assert.ThrowsAsync<InvalidOperationException>(() => training.SyncAsync());
        Assert.ThrowsAsync<InvalidOperationException>(() => training.SyncAsync());
        var reopened = new TrainingSyncService(connection, files);
        Assert.That((await reopened.ReadAsync()).Pending.Single(), Is.EqualTo(revised));
        Assert.That(await reopened.SyncAsync(), Is.EqualTo(conflicts));
        var remaining = (await reopened.ReadAsync()).Pending;
        Assert.That(remaining, Has.Count.EqualTo(conflicts));
        if (conflicts > 0)
        {
            Assert.That(remaining.Single(), Is.EqualTo(revised with { Status = status }));
            Assert.That(await reopened.DiscardConflictsAsync(), Is.Empty);
            Assert.That((await training.ReadAsync()).Pending, Is.Empty);
        }
        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Creates a connection isolated from real PC settings and network traffic.</summary>
    /// <param name="store">Temporary pending foods.</param>
    /// <param name="preferences">Isolated device settings.</param>
    /// <param name="handler">Scripted PC transport.</param>
    /// <returns>The configured connection.</returns>
    private static SyncService Connection(LocalFoodStore store, MemoryPreferences preferences, ScriptedHttpHandler handler)
    {
        return new SyncService(store, preferences, new MemorySecureStorage(),
            (origin, fingerprint, timeout) => new HttpClient(handler, false) { BaseAddress = origin, Timeout = timeout })
        {
            Address = "https://pc.invalid"
        };
    }

    /// <summary>Builds a single food receipt.</summary>
    /// <param name="foodId">Imported food.</param>
    /// <param name="servingIds">Serving acknowledgements returned by the PC.</param>
    /// <returns>The simulated response.</returns>
    private static HttpResponseMessage FoodReceipt(Guid foodId, Guid[] servingIds)
    {
        return ScriptedHttpHandler.Json(JsonSerializer.Serialize(new
        {
            imported = 1, skipped = 0, acknowledgedIds = new[] { foodId }, acknowledgedServingIds = servingIds
        }));
    }

    /// <summary>Builds a training reply with a single weight outcome.</summary>
    /// <param name="programmes">The returned training library.</param>
    /// <param name="changeId">Acknowledged edit.</param>
    /// <param name="status">Outcome of that edit.</param>
    /// <returns>The simulated response.</returns>
    private static HttpResponseMessage TrainingReceipt(Programmes programmes, Guid changeId, string status)
    {
        return ScriptedHttpHandler.Json(JsonSerializer.Serialize(new { programmes, results = new[] { new { changeId, status } } }));
    }
}
