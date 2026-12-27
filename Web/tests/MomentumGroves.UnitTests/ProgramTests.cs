using System.Net;
using System.Reflection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using MomentumGroves.Controllers;
using MomentumGroves.Data;
using MomentumGroves.Service;
using MomentumGroves.Tests.Services;

namespace MomentumGroves.Tests;

[TestFixture, NonParallelizable]
public sealed class ProgramTests : DatabaseServiceTests
{
    /// <summary>Checks that the private sync listener exposes only the intended HTTPS routes and methods.</summary>
    /// <param name="localAddress">Local address receiving the request.</param>
    /// <param name="scheme">Incoming transport scheme.</param>
    /// <param name="method">HTTP verb.</param>
    /// <param name="path">Requested resource.</param>
    /// <param name="expected">Expected status before local database initialization.</param>
    /// <returns>The completed in-memory listener boundary check.</returns>
    [TestCase("192.168.10.5", "https", "GET", "/Admin", 404)]
    [TestCase("::ffff:192.168.10.5", "https", "GET", "/api/momentum-data", 404)]
    [TestCase("192.168.10.5", "http", "POST", "/api/mobile/foods/import", 404)]
    [TestCase("192.168.10.5", "https", "GET", "/api/mobile/foods/import", 404)]
    [TestCase("192.168.10.5", "https", "DELETE", "/api/mobile/training/sync", 404)]
    [TestCase("192.168.10.5", "https", "POST", "/api/mobile/foods/catalogue", 503)]
    [TestCase("192.168.10.5", "https", "POST", "/api/mobile/foods/import", 503)]
    [TestCase("192.168.10.5", "https", "GET", "/api/mobile/training/sync", 503)]
    [TestCase("192.168.10.5", "https", "POST", "/api/mobile/training/sync", 503)]
    [TestCase("::ffff:127.0.0.1", "https", "GET", "/api/momentum-data", 503)]
    public async Task PrivateListenerFiltersBeforeSetup(string localAddress, string scheme, string method, string path, int expected)
    {
        await using var application = new StartupFactory(Environment.ContentRootPath, mobileSyncPort: "5123");
        var result = await application.Server.SendAsync(context =>
        {
            context.Connection.LocalIpAddress = IPAddress.Parse(localAddress);
            context.Connection.LocalPort = 5123;
            context.Connection.RemoteIpAddress = IPAddress.Parse("192.168.10.6");
            context.Request.Host = new Microsoft.AspNetCore.Http.HostString("localhost", 5123);
            context.Request.Method = method;
            context.Request.Scheme = scheme;
            context.Request.Path = path;
        });
        Assert.That(result.Response.StatusCode, Is.EqualTo(expected));
        Assert.That(Directory.EnumerateFiles(DataPath("")), Is.Empty);
    }

    /// <summary>Checks that a first visit redirects to local setup without a redirect loop.</summary>
    /// <returns>The completed first-run routing check.</returns>
    [Test]
    public async Task MissingDatabasesRedirectPageRequestsToSetupOnlyOnce()
    {
        await using var application = new StartupFactory(Environment.ContentRootPath);
        using var client = application.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        using var redirect = await client.GetAsync("/Food");
        Assert.That(redirect.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(redirect.Headers.Location?.OriginalString, Is.EqualTo("/database-setup"));
        var setup = await application.Server.SendAsync(context =>
        {
            context.Request.Method = "GET";
            context.Request.Host = new Microsoft.AspNetCore.Http.HostString("localhost");
            context.Request.Scheme = "https";
            context.Request.Path = "/database-setup";
            context.Connection.RemoteIpAddress = IPAddress.Loopback;
        });
        Assert.That(setup.Response.StatusCode, Is.EqualTo(200));
        Assert.That(Directory.EnumerateFiles(DataPath("")), Is.Empty);
    }

    private string _originalDirectory = null!;
    private int _originalExitCode;
    private const string Module = "export const testValue = 42;";

    /// <summary>
    /// Runs each entry point from the isolated workspace so it cannot load a developer's dotenv file.
    /// </summary>
    [SetUp]
    public void IsolateStartup()
    {
        _originalDirectory = Directory.GetCurrentDirectory();
        _originalExitCode = System.Environment.ExitCode;
        Directory.SetCurrentDirectory(Environment.ContentRootPath);
        var modules = Path.Combine(Environment.ContentRootPath, "wwwroot", "js");
        Directory.CreateDirectory(modules);
        File.WriteAllText(Path.Combine(modules, "app.js"), Module);
    }

    /// <summary>
    /// Restores the process settings changed by the entry point before the fixture deletes the workspace.
    /// </summary>
    [TearDown]
    public void RestoreProcessSettings()
    {
        Directory.SetCurrentDirectory(_originalDirectory);
        System.Environment.ExitCode = _originalExitCode;
    }

    /// <summary>
    /// Verifies that startup serves diary data when the local databases are ready and reports setup when they are missing.
    /// </summary>
    /// <param name="initialized">Whether the temporary databases have been initialized.</param>
    /// <param name="expectedStatus">The HTTP status expected from the diary data endpoint.</param>
    /// <returns>A task that completes after the response is checked and the host is disposed.</returns>
    [TestCase(true, HttpStatusCode.OK)]
    [TestCase(false, HttpStatusCode.ServiceUnavailable)]
    public async Task Startup_DiaryApiReflectsLocalDatabaseStatus(bool initialized, HttpStatusCode expectedStatus)
    {
        if (initialized)
        {
            using var database = new PersonalDatabase(DataPath(""));
            new DatabaseInitializationService(database).InitializeLocalDatabases();
        }

        await using var application = new StartupFactory(Environment.ContentRootPath);
        using var client = application.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        using var response = await client.GetAsync("/api/momentum-data");

        Assert.That(response.StatusCode, Is.EqualTo(expectedStatus));
        if (initialized)
        {
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/json"));
        }
        else
        {
            Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("Create the local databases"));
        }
    }

    /// <summary>
    /// Verifies that Razor and the startup pipeline agree on the versioned module URL.
    /// </summary>
    /// <returns>A task that completes after checking the module served by the application.</returns>
    [Test]
    public async Task Startup_LayoutModuleUrl_ServesVersionedJavaScript()
    {
        using var database = new PersonalDatabase(DataPath(""));
        new DatabaseInitializationService(database).InitializeLocalDatabases();
        await using var application = new StartupFactory(Environment.ContentRootPath);
        using var client = application.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        var html = await client.GetStringAsync("/");
        var module = System.Text.RegularExpressions.Regex.Match(html, "/js-modules/[0-9a-f]{64}/app[.]js").Value;
        Assert.That(module, Is.Not.Empty);
        using var response = await client.GetAsync(module);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/javascript"));
        Assert.That(response.Headers.CacheControl?.Extensions.Select(extension => extension.Name),
            Does.Contain("immutable"));
        Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo(Module));
    }

    /// <summary>
    /// Verifies that a Testing host rejects a PostgreSQL connection before initializing its schema.
    /// </summary>
    [Test]
    public void Startup_TestingWithPostgres_RejectsConfiguration()
    {
        using var application = new StartupFactory(Environment.ContentRootPath,
            "Host=127.0.0.1;Port=1;Database=unused_test;Username=unused_test;Timeout=1");

        Assert.That(() => application.CreateClient(),
            Throws.TypeOf<InvalidOperationException>().With.Message
                .EqualTo("The Testing environment requires local SQLite storage."));
        Assert.That(Directory.EnumerateFiles(DataPath("")), Is.Empty);
    }

    /// <summary>
    /// Verifies that each migration command returns its usage error before starting the website or touching a database.
    /// </summary>
    /// <param name="command">The migration command invoked without its required arguments.</param>
    [TestCase("migrate-sqlite")]
    [TestCase("migrate-training-images")]
    public void EntryPoint_MigrationWithoutArguments_ReturnsUsageError(string command)
    {
        var entryPoint = typeof(HomeController).Assembly.EntryPoint!;
        System.Environment.ExitCode = 0;

        entryPoint.Invoke(null, BindingFlags.DoNotWrapExceptions, null, [new[] { command }], null);

        Assert.That(System.Environment.ExitCode, Is.EqualTo(2));
        Assert.That(Directory.EnumerateFiles(DataPath("")), Is.Empty);
    }

    /// <summary>
    /// Starts the real application with local settings and a test transport.
    /// </summary>
    /// <param name="contentRoot">The temporary directory that contains all startup test data.</param>
    /// <param name="connectionString">A test-only connection string used to check the startup guard.</param>
    /// <param name="mobileSyncPort">Optional port used by the in-memory sync listener.</param>
    private sealed class StartupFactory(string contentRoot, string? connectionString = null, string? mobileSyncPort = null)
        : WebApplicationFactory<HomeController>
    {
        /// <summary>
        /// Sets the environment before the entry point builds the host to suppress browser launch.
        /// </summary>
        /// <param name="builder">The host builder used to start the application.</param>
        /// <returns>The running test host.</returns>
        protected override IHost CreateHost(IHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            return base.CreateHost(builder);
        }

        /// <summary>
        /// Points the application at the temporary data directory and disables external storage configuration.
        /// </summary>
        /// <param name="builder">The builder used to configure the test website.</param>
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseContentRoot(contentRoot);
            builder.UseWebRoot(Path.Combine(contentRoot, "wwwroot"));
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                    { ["ConnectionStrings:Supabase"] = connectionString, ["MobileSync:Port"] = mobileSyncPort }));
        }
    }
}
