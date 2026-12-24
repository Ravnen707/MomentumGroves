using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MomentumGroves.Configuration;

namespace MomentumGroves.Tests.Configuration;

[TestFixture, NonParallelizable]
public class WebListenersTests
{
    private const string SyncUrl = "Kestrel:Endpoints:MobileSync:Url";
    private const string DesktopUrl = "Kestrel:Endpoints:Desktop:Url";
    private const string CertificatePath = "Kestrel:Endpoints:MobileSync:Certificate:Path";
    private const BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;

    /// <summary>Checks that rejected endpoints cannot reach address discovery or weaken the port filter.</summary>
    /// <param name="url">The invalid listener URL.</param>
    /// <param name="reason">The expected validation failure.</param>
    [TestCase("http://192.168.0.190:5000", "HTTPS URL")]
    [TestCase("https://192.168.0.190:5001", "MobileSync:Port")]
    [TestCase("https://0.0.0.0:5000", "private LAN address")]
    [TestCase("https://[::]:5000", "private LAN address")]
    [TestCase("https://127.0.0.1:5000", "private LAN address")]
    [TestCase("https://[::1]:5000", "private LAN address")]
    [TestCase("https://203.0.113.1:5000", "private LAN address")]
    [TestCase("https://example.org:5000", "private LAN address")]
    public void InvalidSyncEndpointIsRejected(string url, string reason)
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.Configuration[SyncUrl] = url;
        builder.Configuration["MobileSync:Port"] = "5000";

        Assert.That(() => WebListeners.Configure(builder),
            Throws.TypeOf<InvalidOperationException>().With.Message.Contains(reason));
    }

    /// <summary>Checks that valid private HTTPS origins preserve their address family and filtered port.</summary>
    /// <param name="url">The configured private HTTPS origin.</param>
    /// <param name="address">The literal LAN address expected after parsing.</param>
    [TestCase("https://192.168.0.190:5443", "192.168.0.190")]
    [TestCase("https://[fd12:3456::1]:5443", "fd12:3456::1")]
    public void PrivateHttpsEndpointKeepsAddressAndPort(string url, string address)
    {
        var readEndpoint = typeof(WebListeners).GetMethod("ReadMobileEndpoint", PrivateStatic)!
            .CreateDelegate<Func<string?, int?, (IPAddress Address, int Port)>>();

        Assert.That(readEndpoint(url, 5443), Is.EqualTo((IPAddress.Parse(address), 5443)));
    }

    /// <summary>Checks that desktop-only startup gives the explicit loopback endpoint priority over wildcard URLs.</summary>
    [Test]
    public void DesktopListenerOverridesWildcardHostingUrls()
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.Configuration["urls"] = "http://0.0.0.0:5000";
        builder.Configuration["preferHostingUrls"] = "true";
        builder.Configuration[DesktopUrl] = "http://127.0.0.1:5100";

        WebListeners.Configure(builder);

        Assert.That(builder.Configuration["preferHostingUrls"], Is.EqualTo("false"));
        Assert.That(builder.Configuration[DesktopUrl], Is.EqualTo("http://127.0.0.1:5100"));
        Assert.That(builder.Configuration.GetSection("Kestrel:Endpoints:MobileSync").Exists(), Is.False);
    }

    /// <summary>Checks that the offline snapshot removes the entire sync endpoint and keeps the original profile intact.</summary>
    /// <param name="desktop">The existing desktop listener, if configured.</param>
    /// <param name="expected">The loopback URL expected in the Kestrel snapshot.</param>
    [TestCase("http://127.0.0.1:5100", "http://127.0.0.1:5100")]
    [TestCase(null, "http://127.0.0.1:5200")]
    public void OfflineStartupKeepsOnlyLoopback(string? desktop, string expected)
    {
        var configuration = new ConfigurationManager();
        configuration["WindowsHost:DesktopUrl"] = "http://127.0.0.1:5200";
        configuration[SyncUrl] = "https://192.168.0.191:5000";
        configuration[CertificatePath] = "test.pfx";
        configuration["Kestrel:Limits:MaxRequestBodySize"] = "65536";
        if (desktop is not null)
        {
            configuration[DesktopUrl] = desktop;
        }

        var offline = typeof(WebListeners).GetMethod("WithoutMobileSync", PrivateStatic)!
            .CreateDelegate<Func<IConfiguration, IConfiguration>>();
        var snapshot = offline(configuration);

        var endpoints = snapshot.GetSection("Endpoints").GetChildren().Select(endpoint => endpoint.Key);
        Assert.That(endpoints, Is.EqualTo(new[] { "Desktop" }));
        Assert.That(snapshot["Endpoints:Desktop:Url"], Is.EqualTo(expected));
        Assert.That(snapshot["Limits:MaxRequestBodySize"], Is.EqualTo("65536"));
        Assert.That(configuration[SyncUrl], Is.EqualTo("https://192.168.0.191:5000"));
        Assert.That(configuration[CertificatePath], Is.EqualTo("test.pfx"));
    }

    /// <summary>Provides synthetic host startup failures without opening sockets or loading certificates.</summary>
    /// <returns>Failure causes and the diagnostic text that distinguishes them.</returns>
    private static IEnumerable<TestCaseData> StartupFailures()
    {
        yield return new TestCaseData(new SocketException((int)SocketError.AddressNotAvailable), "no longer assigned");
        yield return new TestCaseData(new SocketException((int)SocketError.AddressAlreadyInUse), "already in use");
        yield return new TestCaseData(new AddressInUseException("occupied"), "already in use");
        yield return new TestCaseData(new CryptographicException("invalid key"), "HTTPS certificate");
        yield return new TestCaseData(new InvalidOperationException("No server certificate"), "HTTPS certificate");
        yield return new TestCaseData(new FileNotFoundException("missing file"), "missing or inaccessible");
        yield return new TestCaseData(new InvalidOperationException("unexpected failure"), "host log");
    }

    /// <summary>Checks that nested failures receive a safe diagnostic and propagate unchanged to the calling host.</summary>
    /// <param name="cause">The underlying startup failure.</param>
    /// <param name="diagnostic">The distinguishing part of the console message.</param>
    /// <returns>A task that completes after the failed host has shut down and console output is restored.</returns>
    [TestCaseSource(nameof(StartupFailures))]
    public async Task StartupReportsAndRethrowsOriginalFailure(Exception cause, string diagnostic)
    {
        var failure = new IOException("private configuration detail", cause);
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<IHostedService>(_ => throw failure);
        var app = builder.Build();
        var original = Console.Error;
        using var output = new StringWriter();
        try
        {
            Console.SetError(output);
            var thrown = await Assert.ThrowsAsync<IOException>(() => WebListeners.RunAsync(app));
            Assert.That(thrown, Is.SameAs(failure));
        }
        finally
        {
            Console.SetError(original);
        }

        Assert.That(output.ToString(), Does.Contain(diagnostic).And.Not.Contain(failure.Message));
    }
}