using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using MomentumGroves.Controllers;
using MomentumGroves.Data;
using MomentumGroves.Models;
using MomentumGroves.Service;
using MomentumGroves.Tests.Services;

namespace MomentumGroves.Tests.Controllers;

[TestFixture, NonParallelizable]
public sealed class AdminControllerTests : DatabaseServiceTests
{
    /// <summary>
    /// Checks that remote requests cannot access administrative actions or trigger a provider call.
    /// </summary>
    /// <param name="address">The request's remote address.</param>
    /// <returns>A task that completes after all actions are checked.</returns>
    [TestCase(null)]
    [TestCase("192.0.2.1")]
    public async Task AdminActions_RemoteRequest_ReturnForbid(string? address)
    {
        using var database = new PersonalDatabase(DataPath(""));
        using var http =
            new TestHttp(_ => throw new AssertionException("Remote requests must not reach the provider."));
        using var client = http.CreateClient("frida");
        using var controller = CreateController(database, client, address is null ? null : IPAddress.Parse(address));

        Assert.That(await controller.SaveBreaks(new(Json("null"), Json("""{"dates":[]}""")), null!, default), Is.TypeOf<ForbidResult>());
        Assert.That(controller.Index(), Is.TypeOf<ForbidResult>());
        Assert.That(await controller.Status(default), Is.TypeOf<ForbidResult>());
        Assert.That(await controller.Test(default), Is.TypeOf<ForbidResult>());
        Assert.That(await controller.Check(default), Is.TypeOf<ForbidResult>());
        Assert.That(await controller.Install(new(7, "9"), default),
            Is.TypeOf<ForbidResult>());
        Assert.That(http.Requests, Is.Empty);
    }

    /// <summary>
    /// Checks that a loopback request sees installed data and can request diagnostics.
    /// </summary>
    /// <returns>A task that completes after checking the action payloads.</returns>
    [Test]
    public async Task AdminActions_Loopback_ReturnsStatusAndProviderDiagnostics()
    {
        CreateFrida("7.0");
        Sql("frida.db", "INSERT INTO Foods (Id, NameDanish) VALUES (1, 'Apple')");
        using var database = new PersonalDatabase(DataPath(""));
        using var http = new TestHttp(_ => TestHttp.Response("", HttpStatusCode.ServiceUnavailable));
        using var client = http.CreateClient("frida");
        using var controller = CreateController(database, client, IPAddress.Loopback);

        var view = (ViewResult)controller.Index();
        var status = (OkObjectResult)await controller.Status(default);
        var diagnostics = (OkObjectResult)await controller.Test(default);
        var check = (OkObjectResult)await controller.Check(default);
        var install = (OkObjectResult)await controller.Install(new(7, "9"), default);

        Assert.That(view.Model, Is.TypeOf<AdminTechnicalStatus>());
        var installed = JsonSerializer.SerializeToElement(status.Value);
        Assert.That(installed.GetProperty("version").GetString(), Is.EqualTo("7.0"));
        Assert.That(installed.GetProperty("foodCount").GetInt32(), Is.EqualTo(1));
        Assert.That(JsonSerializer.SerializeToElement(diagnostics.Value).GetProperty("Success").GetBoolean(), Is.False);
        Assert.That(((FridaCheckResult)check.Value!).Success, Is.False);
        Assert.That(((FridaInstallResult)install.Value!).Success, Is.False);
        Assert.That(http.Requests, Has.Count.EqualTo(3));
    }

    /// <summary>
    /// Checks that local install requires both a valid model state and a request body.
    /// </summary>
    /// <param name="invalidModel">Whether to inject a model binding error.</param>
    /// <returns>A task that completes after checking the install response.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task Install_InvalidRequest_ReturnsBadRequestBeforeCallingProvider(bool invalidModel)
    {
        using var database = new PersonalDatabase(DataPath(""));
        using var http =
            new TestHttp(_ => throw new AssertionException("Invalid installs must not reach the provider."));
        using var client = http.CreateClient("frida");
        using var controller = CreateController(database, client, IPAddress.Loopback);
        if (invalidModel)
        {
            controller.ModelState.AddModelError("version", "Invalid version");
        }

        Assert.That(await controller.Install(invalidModel ? new(7, "9") : null, default),
            Is.TypeOf<BadRequestResult>());
        Assert.That(http.Requests, Is.Empty);
    }

    /// <summary>
    /// Creates an admin controller backed by isolated storage and a scripted provider.
    /// </summary>
    /// <param name="database">The temporary database configuration.</param>
    /// <param name="client">The HTTP client used for Frida requests.</param>
    /// <param name="address">The caller's remote address.</param>
    /// <returns>The controller ready to handle a request.</returns>
    private AdminController CreateController(PersonalDatabase database, HttpClient client, IPAddress? address)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = address;
        return new AdminController(new FridaUpdateService(client, Environment, NullLogger<FridaUpdateService>.Instance),
            new AdminTechnicalStatusService(database, new TrainingImageService(Environment)))
        {
            ControllerContext = new() { HttpContext = context }
        };
    }

    /// <summary>Checks local calendar validation, deduplication and stale editor protection.</summary>
    /// <returns>The completed administration workflow and stored calendar check.</returns>
    [Test]
    public async Task LocalCalendarRejectsInvalidAndStaleReplacements()
    {
        using var database = new PersonalDatabase(DataPath(""));
        using var http = new TestHttp(request => throw new AssertionException("Calendar edits must stay local."));
        using var client = http.CreateClient("frida");
        using var controller = CreateController(database, client, IPAddress.Loopback);
        var data = new MomentumDataService(Environment, NullLogger<MomentumDataService>.Instance);
        var invalid = new NutritionStateChange(Json("null"), Json("""{"dates":["04-31"]}"""));
        Assert.That(await controller.SaveBreaks(invalid, data, default), Is.TypeOf<BadRequestObjectResult>());
        var change = invalid with { Value = Json("""{"dates":["02-29","2028-02-29","02-29"]}""") };
        Assert.That(await controller.SaveBreaks(change, data, default), Is.TypeOf<NoContentResult>());
        var stale = change with { Value = Json("""{"dates":[]}""") };
        Assert.That(await controller.SaveBreaks(stale, data, default), Is.TypeOf<ConflictResult>());
        var stored = (await data.ReadAllAsync(default))["sunhed.nutrition-breaks.v1"];
        Assert.That(JsonElement.DeepEquals(stored, Json("""{"dates":["02-29","2028-02-29"]}""")), Is.True);
    }
}
