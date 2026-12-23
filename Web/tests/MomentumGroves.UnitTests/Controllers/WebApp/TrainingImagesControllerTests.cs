using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MomentumGroves.Controllers;
using MomentumGroves.Data.TrainingImages;
using Microsoft.Extensions.Logging.Abstractions;
using MomentumGroves.Repositories;
using MomentumGroves.Service;
using MomentumGroves.Tests.Services;

namespace MomentumGroves.Tests.Controllers.WebApp;

[TestFixture]
public sealed class TrainingImagesControllerTests : DatabaseServiceTests
{
    private const string SyncKey = "test-sync-key-of-sufficient-length";

    /// <summary>
    /// Checks that cloud gallery browsing and upload reject nonlocal browser contexts.
    /// </summary>
    /// <param name="address">The remote address seen by the application.</param>
    /// <param name="host">The host sent with the request.</param>
    /// <param name="header">The optional header indicating a forwarded or cross-site request.</param>
    /// <param name="value">The value for the optional header.</param>
    /// <returns>A task that completes after both actions are checked.</returns>
    [TestCase(null, "localhost", null, null)]
    [TestCase("192.0.2.1", "localhost", null, null)]
    [TestCase("127.0.0.1", "example.test", null, null)]
    [TestCase("127.0.0.1", "192.0.2.1", null, null)]
    [TestCase("127.0.0.1", "localhost", "Forwarded", "for=192.0.2.1")]
    [TestCase("127.0.0.1", "localhost", "X-Forwarded-For", "192.0.2.1")]
    [TestCase("127.0.0.1", "localhost", "Sec-Fetch-Site", "cross-site")]
    [TestCase("127.0.0.1", "localhost", "Sec-Fetch-Site", "same-site")]
    public async Task ListAndUpload_NonlocalBrowser_ReturnNotFound(string? address, string host, string? header,
        string? value)
    {
        using var handler =
            new TestHttp(_ => throw new AssertionException("Denied requests must not access the provider."));
        using var client = handler.CreateClient("test-storage");
        var controller = CreateController(client);
        controller.HttpContext.Connection.RemoteIpAddress = address is null ? null : IPAddress.Parse(address);
        controller.Request.Host = new HostString(host);
        if (header is not null)
        {
            controller.Request.Headers[header] = value;
        }

        Assert.That((await controller.List(default)).Result, Is.TypeOf<NotFoundResult>());
        Assert.That((await controller.Upload(null!, default)).Result, Is.TypeOf<NotFoundResult>());
        Assert.That(handler.Requests, Is.Empty);
    }

    /// <summary>
    /// Checks local upload validation and the response URL for a stored image.
    /// </summary>
    /// <param name="scenario">The upload payload to exercise.</param>
    /// <returns>A task that completes after checking the response and local gallery.</returns>
    [TestCase("empty")]
    [TestCase("oversized")]
    [TestCase("invalid signature")]
    [TestCase("valid")]
    public async Task Upload_LocalStorage_ValidatesAndReturnsCreatedForAnImage(string scenario)
    {
        var controller = CreateController();
        var bytes = scenario switch
        {
            "empty" => [],
            "oversized" => new byte[TrainingImageService.MaxUploadBytes + 1],
            "invalid signature" => [1, 2, 3],
            "valid" => Convert.FromHexString("89504E470D0A1A0A"),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
        using var stream = new MemoryStream(bytes);
        var file = new FormFile(stream, 0, bytes.Length, "file", "lift.png");

        var result = await controller.Upload(file, default);
        var gallery =
            (IReadOnlyList<Models.TrainingPicture>)((OkObjectResult)(await controller.List(default)).Result!).Value!;

        if (scenario == "valid")
        {
            Assert.That(((CreatedResult)result.Result!).Location, Is.EqualTo(gallery.Single().Url));
        }
        else
        {
            Assert.That(result.Result, Is.TypeOf<BadRequestObjectResult>());
            Assert.That(gallery, Is.Empty);
        }
    }

    /// <summary>
    /// Checks access control and provider outcomes for cloud picture reads.
    /// </summary>
    /// <param name="scenario">The request or provider outcome being exercised.</param>
    /// <param name="status">The expected HTTP status.</param>
    /// <param name="providerCalls">The number of expected storage requests.</param>
    /// <returns>A task that completes after checking status, access and image bytes.</returns>
    [TestCase("standalone", 404, 0)]
    [TestCase("remote http", 404, 0)]
    [TestCase("remote invalid key", 404, 0)]
    [TestCase("remote valid key", 200, 1)]
    [TestCase("local IPv6", 200, 1)]
    [TestCase("unsafe filename", 404, 0)]
    [TestCase("missing object", 404, 1)]
    [TestCase("storage unavailable", 503, 1)]
    public async Task Read_CloudImage_EnforcesAccessAndMapsProviderOutcome(string scenario, int status,
        int providerCalls)
    {
        var bytes = Convert.FromHexString("89504E470D0A1A0A");
        using var handler = new TestHttp(_ => scenario switch
        {
            "missing object" => TestHttp.Response("", HttpStatusCode.NotFound),
            "storage unavailable" => TestHttp.Response("", HttpStatusCode.ServiceUnavailable),
            _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(bytes) { Headers = { ContentType = new("image/png") } }
            }
        });
        using var client = handler.CreateClient("test-storage");
        var controller = CreateController(scenario == "standalone" ? null : client);
        var sync = new MobileFoodSyncService(TestHttp.Configuration(("MobileSync:Key", SyncKey)),
            new MobileFoodSyncRepository(Environment), NullLogger<MobileFoodSyncService>.Instance);
        if (scenario.StartsWith("remote", StringComparison.Ordinal))
        {
            controller.HttpContext.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.1");
            controller.Request.Scheme = scenario == "remote http" ? "http" : "https";
            controller.Request.Headers["X-Momentum-Sync-Key"] = scenario == "remote invalid key" ? "wrong" : SyncKey;
        }

        if (scenario == "local IPv6")
        {
            controller.Request.Host = new HostString("[::1]");
            controller.HttpContext.Connection.RemoteIpAddress = IPAddress.Loopback.MapToIPv6();
        }

        var response = await controller.Read(scenario == "unsafe filename" ? "../lift.png" : "lift.png", sync, default);

        Assert.That(handler.Requests, Has.Count.EqualTo(providerCalls));
        if (status == 200)
        {
            var file = (FileContentResult)response;
            Assert.That(file.FileContents, Is.EqualTo(bytes));
            Assert.That(file.ContentType, Is.EqualTo("image/png"));
            Assert.That(controller.Response.Headers.CacheControl.ToString(), Is.EqualTo("private, no-store"));
            Assert.That(controller.Response.Headers["Cross-Origin-Resource-Policy"].ToString(),
                Is.EqualTo("same-origin"));
        }
        else
        {
            Assert.That(((StatusCodeResult)response).StatusCode, Is.EqualTo(status));
        }
    }

    /// <summary>
    /// Checks that an unsuccessful cloud upload returns 503.
    /// </summary>
    /// <returns>A task that completes after checking the upload response.</returns>
    [Test]
    public async Task Upload_CloudStorageUnavailable_ReturnsServiceUnavailable()
    {
        using var handler = new TestHttp(_ => TestHttp.Response("", HttpStatusCode.ServiceUnavailable));
        using var client = handler.CreateClient("test-storage");
        var controller = CreateController(client);
        using var stream = new MemoryStream(Convert.FromHexString("89504E470D0A1A0A"));
        var upload = new FormFile(stream, 0, stream.Length, "file", "lift.png");

        var response = await controller.Upload(upload, default);

        Assert.That(((ObjectResult)response.Result!).StatusCode, Is.EqualTo(503));
        Assert.That(handler.Requests, Has.Count.EqualTo(1));
    }

    /// <summary>
    /// Checks that a loopback request can list supported cloud images.
    /// </summary>
    /// <returns>A task that completes after checking the returned gallery.</returns>
    [Test]
    public async Task List_LoopbackCloudRequest_ReturnsSupportedPictures()
    {
        using var handler = new TestHttp(_ => TestHttp.Response("""[{"name":"lift.png"},{"name":"notes.txt"}]"""));
        using var client = handler.CreateClient("test-storage");
        var controller = CreateController(client);

        var response = await controller.List(default);

        var gallery = (IReadOnlyList<Models.TrainingPicture>)((OkObjectResult)response.Result!).Value!;
        Assert.That(gallery.Single().Url, Does.EndWith("/lift.png"));
        Assert.That(handler.Requests, Has.Count.EqualTo(1));
    }

    /// <summary>
    /// Creates a loopback controller with isolated local files and optional scripted cloud storage.
    /// </summary>
    /// <param name="client">The fake storage client, or null for standalone storage.</param>
    /// <returns>The controller with request metadata ready to customize.</returns>
    private TrainingImagesController CreateController(HttpClient? client = null)
    {
        Environment.WebRootPath = Path.Combine(Environment.ContentRootPath, "wwwroot");
        var store = client is null
            ? null
            : new SupabaseTrainingImageStore(client, TestHttp.Configuration(
                ("TrainingImages:SupabaseUrl", "https://storage.example.test"),
                ("TrainingImages:ServerKey", "unused-test-value")));
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Loopback;
        context.Request.Host = new HostString("localhost");
        return new TrainingImagesController(new TrainingImageService(Environment, store))
        {
            ControllerContext = new() { HttpContext = context }
        };
    }

    /// <summary>
    /// Checks that an unavailable cloud gallery returns HTTP 503 even when local images exist.
    /// </summary>
    /// <returns>A task that completes after the controller response and provider request are checked.</returns>
    [Test]
    public async Task List_CloudStorageUnavailable_ReturnsServiceUnavailable()
    {
        var gallery = Path.Combine(Environment.ContentRootPath, "wwwroot", "TrainingImages");
        Directory.CreateDirectory(gallery);
        await File.WriteAllBytesAsync(Path.Combine(gallery, "local.png"), []);

        using var handler = new TestHttp(_ => TestHttp.Response("", HttpStatusCode.ServiceUnavailable));
        using var client = handler.CreateClient("test-storage");
        var configuration = TestHttp.Configuration(
            ("TrainingImages:SupabaseUrl", "https://storage.example.test"),
            ("TrainingImages:ServerKey", "unused-test-value"));
        var store = new SupabaseTrainingImageStore(client, configuration);
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Loopback;
        context.Request.Host = new HostString("localhost");
        var controller = new TrainingImagesController(new TrainingImageService(Environment, store))
        {
            ControllerContext = new ControllerContext { HttpContext = context }
        };

        var result = await controller.List(default);

        Assert.That(result.Result, Is.TypeOf<StatusCodeResult>()
            .With.Property(nameof(StatusCodeResult.StatusCode)).EqualTo(StatusCodes.Status503ServiceUnavailable));
        Assert.That(handler.Requests, Has.Count.EqualTo(1));
    }
}