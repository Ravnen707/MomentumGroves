using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using MomentumGroves.Controllers;
using MomentumGroves.Models;
using MomentumGroves.Repositories;
using MomentumGroves.Service;
using MomentumGroves.Tests.Services;

namespace MomentumGroves.Tests.Controllers;

[TestFixture]
public sealed class MobileFoodSyncControllerTests : DatabaseServiceTests
{
    private const string SyncKey = "test-sync-key-of-sufficient-length";
    private FoodLibraryService _library = null!;

    /// <summary>
    /// Initializes the temporary library schema before requests can reach the import repository.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        _library = new FoodLibraryService(Environment, NullLogger<FoodLibraryService>.Instance);
    }

    /// <summary>
    /// Checks authentication and validation before the mobile endpoint writes to the library.
    /// </summary>
    /// <param name="key">The key supplied in the request header.</param>
    /// <param name="body">The submitted JSON batch.</param>
    /// <param name="status">The expected HTTP status.</param>
    [TestCase("", "[]", 401)]
    [TestCase("incorrect", "[]", 401)]
    [TestCase(SyncKey, "{}", 400)]
    [TestCase(SyncKey, "null", 400)]
    [TestCase(SyncKey, "[null]", 400)]
    public void Import_RejectedRequest_ReturnsExpectedStatusWithoutSaving(string key, string body, int status)
    {
        var controller = CreateController();
        controller.Request.Headers["X-Momentum-Sync-Key"] = key;

        var result = controller.Import(Json(body));

        Assert.That(((IStatusCodeActionResult)result.Result!).StatusCode, Is.EqualTo(status));
        Assert.That(_library.Foods(), Is.Empty);
    }

    /// <summary>
    /// Checks that a valid mobile batch is acknowledged and stored only once.
    /// </summary>
    [Test]
    public void Import_RepeatedValidBatch_AcknowledgesBothRequestsAndPersistsOneFood()
    {
        var controller = CreateController();
        controller.Request.Headers["X-Momentum-Sync-Key"] = SyncKey;
        var body = Json("""
                        [{"id":"0e014e14-ef04-427b-94af-f99aaef3ac65","name":"Apple","unit":"g","kcal":52,"protein":0,"carbs":14,"fat":0}]
                        """);

        var first = (MobileFoodImportResult)((OkObjectResult)controller.Import(body).Result!).Value!;
        var second = (MobileFoodImportResult)((OkObjectResult)controller.Import(body).Result!).Value!;

        var mobileId = Guid.Parse("0e014e14-ef04-427b-94af-f99aaef3ac65");
        Assert.That(first.Imported, Is.EqualTo(1));
        Assert.That(first.AcknowledgedIds, Is.EqualTo(new[] { mobileId }));
        Assert.That(second.Imported, Is.Zero);
        Assert.That(second.AcknowledgedIds, Is.EqualTo(new[] { mobileId }));
        Assert.That(_library.Foods().Single().Name, Is.EqualTo("Apple"));
    }

    /// <summary>
    /// Checks that an authenticated empty batch succeeds without adding foods.
    /// </summary>
    [Test]
    public void Import_EmptyBatch_ReturnsZeroCounts()
    {
        var controller = CreateController();
        controller.Request.Headers["X-Momentum-Sync-Key"] = SyncKey;

        var response = (OkObjectResult)controller.Import(Json("[]")).Result!;

        var summary = (MobileFoodImportResult)response.Value!;
        Assert.That(summary.Received, Is.Zero);
        Assert.That(summary.Imported, Is.Zero);
        Assert.That(summary.Skipped, Is.Zero);
        Assert.That(summary.AcknowledgedIds, Is.Empty);
    }

    /// <summary>
    /// Creates the endpoint with a test-only key and isolated SQLite data.
    /// </summary>
    /// <returns>The controller with an initialized request context.</returns>
    private MobileFoodSyncController CreateController()
    {
        var repository = new MobileFoodSyncRepository(Environment);
        var service = new MobileFoodSyncService(TestHttp.Configuration(("MobileSync:Key", SyncKey)), repository,
            NullLogger<MobileFoodSyncService>.Instance);
        return new MobileFoodSyncController(service)
            { ControllerContext = new() { HttpContext = new DefaultHttpContext() } };
    }

    /// <summary>Checks that rejected catalogue requests cannot reach either provider.</summary>
    /// <param name="key">Mobile synchronization credential.</param>
    /// <param name="length">Length of the trimmed search.</param>
    /// <param name="status">Required rejection status.</param>
    /// <returns>The completed authorization and query boundary check.</returns>
    [TestCase("", 0, 401)]
    [TestCase("invalid", 2, 401)]
    [TestCase(SyncKey, 0, 400)]
    [TestCase(SyncKey, 1, 400)]
    [TestCase(SyncKey, 81, 400)]
    public async Task RejectedCatalogueRequestDoesNotContactProviders(string key, int length, int status)
    {
        var controller = CreateController();
        controller.Request.Headers["X-Momentum-Sync-Key"] = key;
        var result = await controller.Catalogue(" " + new string('a', length) + " ", true, null!, null!, default);
        Assert.That(((IStatusCodeActionResult)result).StatusCode, Is.EqualTo(status));
        Assert.That(_library.Foods(), Is.Empty);
    }

    /// <summary>Checks provider selection, inclusive query limits and failure responses without fallback.</summary>
    /// <param name="drinks">Whether the user selected the external drink provider.</param>
    /// <param name="available">Whether the selected provider is available.</param>
    /// <returns>The completed catalogue response check.</returns>
    [NonParallelizable]
    [TestCase(true, true)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(false, false)]
    public async Task CatalogueUsesOnlyRequestedProvider(bool drinks, bool available)
    {
        var controller = CreateController();
        controller.Request.Headers["X-Momentum-Sync-Key"] = SyncKey;
        var name = new string('a', 80);
        if (!drinks && available)
        {
            CreateFrida();
            Sql("frida.db", "INSERT INTO Foods(NameDanish,Kcal,Protein,Carbs,Fat) VALUES($name,50,2,6,2)", ("$name", name));
        }

        using var http = new TestHttp(request => available
            ? TestHttp.Response("""[{"product_name":"Water","nutriments":{"energy-kcal_100ml":0}}]""")
            : TestHttp.Response("offline", System.Net.HttpStatusCode.ServiceUnavailable));
        using var cache = new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions());
        var beverages = new DrinkService(http, cache, NullLogger<DrinkService>.Instance);
        var foods = new FoodService(Environment, NullLogger<FoodService>.Instance);
        DrinkSearchTestClock.SetLastSearch(DateTimeOffset.MinValue);
        try
        {
            var result = await controller.Catalogue(drinks ? " Wa " : $"  {name}  ", drinks, foods, beverages, default);
            Assert.That(http.Requests, Has.Count.EqualTo(drinks ? 1 : 0));
            if (!available)
            {
                Assert.That(((IStatusCodeActionResult)result).StatusCode, Is.EqualTo(503));
                return;
            }

            var payload = ((OkObjectResult)result).Value!;
            if (drinks)
            {
                Assert.That(((IEnumerable<DrinkResult>)payload).Single().Name, Is.EqualTo("Water"));
            }
            else
            {
                Assert.That(((IEnumerable<FoodResult>)payload).Single().Name, Is.EqualTo(name));
            }
        }
        finally
        {
            DrinkSearchTestClock.SetLastSearch(DateTimeOffset.MinValue);
        }
    }

    /// <summary>Rejects a duplicate name with an incompatible serving source and rolls back earlier rows in the batch.</summary>
    [Test]
    public void ConflictingServingImportReturnsConflictWithoutPartialAcknowledgement()
    {
        var controller = CreateController();
        controller.Request.Headers["X-Momentum-Sync-Key"] = SyncKey;
        _library.SaveFood(null, new("Apple", "g", 52, 1, 14, 0, 3));
        var batch = Json("""
            [{"id":"0e014e14-ef04-427b-94af-f99aaef3ac65","name":"Pear","unit":"g","kcal":52,"protein":0,"carbs":14,"fat":0},
             {"id":"0e014e14-ef04-427b-94af-f99aaef3ac66","name":"Apple","unit":"ml","kcal":52,"protein":0,"carbs":14,"fat":0,
              "servings":[{"id":"0e014e14-ef04-427b-94af-f99aaef3ac67","name":"Cup","weight":100}]}]
            """);
        Assert.That(controller.Import(batch).Result, Is.TypeOf<ConflictObjectResult>());
        Assert.That(_library.Foods().Single().Name, Is.EqualTo("Apple"));
        Assert.That(_library.Servings(null), Is.Empty);
    }
}
