using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using MomentumGroves.Controllers;
using MomentumGroves.Data;
using MomentumGroves.Models;
using MomentumGroves.Service;
using MomentumGroves.Tests.Services;

namespace MomentumGroves.Tests.Controllers;

[TestFixture]
public sealed class DatabaseInitializationControllerTests : DatabaseServiceTests
{
    /// <summary>
    /// Checks that setup actions reject requests without a loopback address.
    /// </summary>
    /// <param name="address">The remote address, or null when unavailable.</param>
    [TestCase(null)]
    [TestCase("192.0.2.1")]
    public void SetupActions_RemoteRequest_RejectsWithoutCreatingFiles(string? address)
    {
        using var database = new PersonalDatabase(DataPath(""), allowImplicitSqliteCreation: false);
        using var controller = CreateController(database, address is null ? null : IPAddress.Parse(address));

        Assert.That(((StatusCodeResult)controller.Index()).StatusCode, Is.EqualTo(403));
        Assert.That(((StatusCodeResult)controller.Status()).StatusCode, Is.EqualTo(403));
        Assert.That(((StatusCodeResult)controller.Initialize(false)).StatusCode, Is.EqualTo(403));
        Assert.That(Directory.EnumerateFiles(DataPath("")), Is.Empty);
    }

    /// <summary>
    /// Checks that local setup reports missing databases and redirects after initialization.
    /// </summary>
    /// <param name="showModal">Whether initialization should render a view.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void Initialize_LocalRequest_CreatesDatabasesAndReturnsRequestedResult(bool showModal)
    {
        using var database = new PersonalDatabase(DataPath(""), allowImplicitSqliteCreation: false);
        using var controller = CreateController(database, IPAddress.Loopback);

        Assert.That(((ViewResult)controller.Index()).Model, Is.TypeOf<DatabaseInitializationStatus>());
        Assert.That(((DatabaseInitializationStatus)((OkObjectResult)controller.Status()).Value!).RequiresLocalSetup,
            Is.True);

        var response = controller.Initialize(showModal);
        var status =
            (DatabaseInitializationStatus)
            (showModal ? ((ViewResult)response).Model! : ((OkObjectResult)response).Value!)!;

        Assert.That(status.RequiresLocalSetup, Is.False);
        Assert.That(((RedirectToActionResult)controller.Index()).ControllerName, Is.EqualTo("Home"));
    }

    /// <summary>
    /// Checks that a blocked database path produces an HTTP error and records the original failure.
    /// </summary>
    /// <param name="showModal">Whether the controller should present the error in the setup view.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void Initialize_FilePathBlocked_ReturnsServerError(bool showModal)
    {
        var blockedRoot = DataPath("blocked");
        File.WriteAllText(blockedRoot, "file blocks directory creation");
        using var database = new PersonalDatabase(blockedRoot, allowImplicitSqliteCreation: false);
        var logger = new TestLogger<DatabaseInitializationController>();
        using var controller = new DatabaseInitializationController(new DatabaseInitializationService(database), logger)
        {
            ControllerContext = new() { HttpContext = new DefaultHttpContext() }
        };
        controller.HttpContext.Connection.RemoteIpAddress = IPAddress.Loopback;

        var result = controller.Initialize(showModal);

        Assert.That(controller.Response.StatusCode, Is.EqualTo(500));
        Assert.That(logger.Entries.Single().Exception, Is.Not.Null);
        if (showModal)
        {
            Assert.That(((ViewResult)result).ViewName, Is.EqualTo(nameof(controller.Index)));
            Assert.That(controller.ModelState.IsValid, Is.False);
        }
        else
        {
            Assert.That(((ObjectResult)result).StatusCode, Is.EqualTo(500));
        }
    }

    /// <summary>
    /// Creates a controller with the supplied database and remote address.
    /// </summary>
    /// <param name="database">The temporary database configuration.</param>
    /// <param name="address">The request's remote address.</param>
    /// <returns>The controller with an isolated request context.</returns>
    private static DatabaseInitializationController CreateController(PersonalDatabase database, IPAddress? address)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = address;
        return new DatabaseInitializationController(new DatabaseInitializationService(database),
                NullLogger<DatabaseInitializationController>.Instance)
            { ControllerContext = new() { HttpContext = context } };
    }
}