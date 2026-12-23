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
}