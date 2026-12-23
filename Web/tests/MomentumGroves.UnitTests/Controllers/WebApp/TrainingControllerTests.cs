using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using MomentumGroves.Controllers;
using MomentumGroves.Models;
using MomentumGroves.Repositories;
using MomentumGroves.Service;
using MomentumGroves.Tests.Services;

namespace MomentumGroves.Tests.Controllers;

[TestFixture]
public sealed class TrainingControllerTests : DatabaseServiceTests
{
    private const string SyncKey = "test-sync-key-of-sufficient-length";
    private TrainingController _controller = null!;
    private MomentumDataService _data = null!;
    private MobileFoodSyncService _authentication = null!;

    /// <summary>
    /// Creates a controller and services with isolated storage and a test-only sync key.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        _controller = new TrainingController { ControllerContext = new() { HttpContext = new DefaultHttpContext() } };
        _data = new MomentumDataService(Environment, NullLogger<MomentumDataService>.Instance);
        _authentication = new MobileFoodSyncService(TestHttp.Configuration(("MobileSync:Key", SyncKey)),
            new MobileFoodSyncRepository(Environment), NullLogger<MobileFoodSyncService>.Instance);
    }

    /// <summary>
    /// Disposes the MVC controller after the case.
    /// </summary>
    [TearDown]
    public void TearDown()
    {
        _controller.Dispose();
    }

    /// <summary>
    /// Checks that both mobile actions require HTTPS and the configured key.
    /// </summary>
    /// <param name="scheme">The request scheme.</param>
    /// <param name="key">The supplied authorization key.</param>
    /// <param name="expected">The response type expected from each action.</param>
    /// <returns>A task that completes after both responses are checked.</returns>
    [TestCase("http", SyncKey, typeof(BadRequestResult))]
    [TestCase("https", "wrong", typeof(UnauthorizedResult))]
    public async Task MobileActions_InvalidTransportOrKey_RejectBothRequests(string scheme, string key, Type expected)
    {
        _controller.Request.Scheme = scheme;
        _controller.Request.Headers["X-Momentum-Sync-Key"] = key;

        Assert.That(await _controller.Snapshot(_data, _authentication, default), Is.TypeOf(expected));
        Assert.That(await _controller.Sync(_data, _authentication, [], default), Is.TypeOf(expected));
    }

    /// <summary>
    /// Checks that a saved training document is served with an ETag and a matching request returns 304.
    /// </summary>
    /// <returns>A task that completes after the conditional response is checked.</returns>
    [Test]
    public async Task Snapshot_UsesVersionForConditionalRequests()
    {
        _controller.Request.Scheme = "https";
        _controller.Request.Headers["X-Momentum-Sync-Key"] = SyncKey;
        var programmes = Json("""{"groups":[]}""");
        Assert.That(await _controller.Save(_data, new(programmes, []), default), Is.TypeOf<NoContentResult>());

        var first = (OkObjectResult)await _controller.Snapshot(_data, _authentication, default);
        var version = _controller.Response.Headers.ETag.ToString();
        _controller.Request.Headers.IfNoneMatch = version;

        Assert.That(first.Value, Is.TypeOf<TrainingSyncResult>());
        Assert.That(version, Does.StartWith("\"").And.EndWith("\""));
        Assert.That(_controller.Response.Headers.CacheControl.ToString(), Is.EqualTo("no-store"));
        Assert.That(((StatusCodeResult)await _controller.Snapshot(_data, _authentication, default)).StatusCode,
            Is.EqualTo(304));
    }

    /// <summary>
    /// Checks the mobile sync response for accepted edits and both validation gates.
    /// </summary>
    /// <param name="scenario">Whether the edits are valid, invalid, or fail model binding.</param>
    /// <returns>A task that completes after checking the response and response headers.</returns>
    [TestCase("valid")]
    [TestCase("invalid edits")]
    [TestCase("invalid model")]
    public async Task Sync_AuthorizedRequest_ValidatesAndReturnsVersion(string scenario)
    {
        _controller.Request.Scheme = "https";
        _controller.Request.Headers["X-Momentum-Sync-Key"] = SyncKey;
        if (scenario == "invalid model")
        {
            _controller.ModelState.AddModelError("edits", "Invalid request");
        }

        List<TrainingWeightEdit> edits = scenario == "invalid edits" ? [null!] : [];

        var result = await _controller.Sync(_data, _authentication, edits, default);

        if (scenario == "valid")
        {
            Assert.That(((OkObjectResult)result).Value, Is.TypeOf<TrainingSyncResult>());
            Assert.That(_controller.Response.Headers.ETag.ToString(), Is.Not.Empty);
            Assert.That(_controller.Response.Headers.CacheControl.ToString(), Is.EqualTo("no-store"));
        }
        else
        {
            Assert.That(result, Is.TypeOf<BadRequestResult>());
            Assert.That(_controller.Response.Headers.ETag.ToString(), Is.Empty);
        }
    }

    /// <summary>
    /// Checks that malformed programme inputs are rejected by the controller or service.
    /// </summary>
    /// <param name="scenario">The invalid request variant.</param>
    /// <returns>A task that completes after checking the bad request.</returns>
    [TestCase("null")]
    [TestCase("array")]
    [TestCase("missing groups")]
    [TestCase("invalid model")]
    public async Task Save_InvalidProgramme_ReturnsBadRequest(string scenario)
    {
        if (scenario == "invalid model")
        {
            _controller.ModelState.AddModelError("programmes", "Invalid request");
        }

        var programmes = Json(scenario == "array" ? "[]" : "{}");
        var save = scenario == "null" ? null : new TrainingSave(programmes, []);

        Assert.That(await _controller.Save(_data, save!, default), Is.TypeOf<BadRequestResult>());
    }

    /// <summary>
    /// Checks that valid completions are saved and invalid requests are rejected.
    /// </summary>
    /// <returns>A task that completes after reading back the saved completion.</returns>
    [Test]
    public async Task Completion_ReportsValidationErrorsAndPersistsValidChange()
    {
        var programmes = Json("""
                              {"dashboardGroupId":"main","groups":[{"id":"main","programmes":[{"id":"push","title":"Push","exercises":[]}]}]}
                              """);
        await _data.SaveTrainingAsync(new(programmes, []), default);
        Assert.That(await _controller.SetCompletion(_data, null, default), Is.TypeOf<BadRequestObjectResult>());

        var change = new TrainingCompletionChange("push", new DateOnly(2026, 1, 5), true);
        Assert.That(await _controller.SetCompletion(_data, change, default), Is.TypeOf<OkObjectResult>());
        var result = (OkObjectResult)await _controller.GetCompletion(_data, default);
        Assert.That(((TrainingCompletionSnapshot)result.Value!).Done.ContainsKey("2026-01-05:push"), Is.True);

        _controller.ModelState.AddModelError("date", "Invalid date");
        Assert.That(await _controller.SetCompletion(_data, change, default), Is.TypeOf<BadRequestObjectResult>());
    }
}