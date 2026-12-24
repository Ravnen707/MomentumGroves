using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Connections;

namespace MomentumGroves.Configuration;

public static class WebListeners
{
    /// <summary>
    /// Resolves the optional private listener once before startup without changing the saved profile.
    /// </summary>
    /// <param name="builder">The host with the effective endpoint and synchronization settings.</param>
    /// <exception cref="InvalidOperationException">The sync listener is outside the private HTTPS boundary.</exception>
    public static void Configure(WebApplicationBuilder builder)
    {
        var configuration = builder.Configuration;
        var kestrel = configuration.GetSection("Kestrel");
        var mobile = kestrel.GetSection("Endpoints:MobileSync");
        if (!mobile.Exists() && !kestrel.GetSection("Endpoints:Desktop").Exists())
        {
            return;
        }

        configuration["preferHostingUrls"] = "false";
        var listeners = mobile.Exists() ? ConfigureMobileSync(configuration, mobile) : kestrel;
        builder.WebHost.ConfigureKestrel(options => options.Configure(listeners, reloadOnChange: false));
    }

    /// <summary>Applies the selected HTTPS origin or omits sync for this run.</summary>
    /// <param name="configuration">The effective host settings.</param>
    /// <param name="mobile">The configured MobileSync endpoint.</param>
    /// <returns>Kestrel settings for the available listeners.</returns>
    private static IConfiguration ConfigureMobileSync(IConfiguration configuration, IConfigurationSection mobile)
    {
        var (address, port) = ReadMobileEndpoint(mobile["Url"], configuration.GetValue<int?>("MobileSync:Port"));
        var selected = LanAddressResolver.Resolve(address);
        if (selected is null)
        {
            Console.Error.WriteLine($"MobileSync address {address} unavailable. No unique LAN replacement. " +
                                    "Sync is disabled until Web restarts with a suitable address.");
            return WithoutMobileSync(configuration);
        }

        var origin = new UriBuilder(Uri.UriSchemeHttps, selected.ToString(), port);
        mobile["Url"] = origin.Uri.GetLeftPart(UriPartial.Authority);
        if (!selected.Equals(address))
        {
            Console.WriteLine($"MobileSync address {address} unavailable. Using {mobile["Url"]} for this run.");
        }

        return configuration.GetSection("Kestrel");
    }

    /// <summary>Validates the HTTPS origin against the port protected by the transport middleware.</summary>
    /// <param name="value">The configured endpoint URL.</param>
    /// <param name="port">The synchronization port.</param>
    /// <returns>The private listener address and matching port.</returns>
    /// <exception cref="InvalidOperationException">The endpoint is outside the private HTTPS boundary.</exception>
    private static (IPAddress Address, int Port) ReadMobileEndpoint(string? value, int? port)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException("MobileSync requires an HTTPS URL.");
        }

        if (url.Port == 0 || url.Port != port)
        {
            throw new InvalidOperationException("The HTTPS port must match MobileSync:Port.");
        }

        if (!IPAddress.TryParse(url.Host, out var address) || !LanAddressResolver.IsPrivateAddress(address))
        {
            throw new InvalidOperationException("MobileSync requires a specific private LAN address.");
        }

        return (address, url.Port);
    }

    /// <summary>
    /// Removes the entire unavailable endpoint, including certificate children, from Kestrel's startup settings.
    /// Keeps an explicit listener so wildcard hosting URLs cannot take over.
    /// </summary>
    /// <param name="configuration">The effective host settings.</param>
    /// <returns>The remaining Kestrel settings with a loopback default if sync was the only listener.</returns>
    private static IConfiguration WithoutMobileSync(IConfiguration configuration)
    {
        var settings = configuration.GetSection("Kestrel").AsEnumerable(makePathsRelative: true).Where(pair =>
            !pair.Key.Equals("Endpoints:MobileSync", StringComparison.OrdinalIgnoreCase) &&
            !pair.Key.StartsWith("Endpoints:MobileSync:", StringComparison.OrdinalIgnoreCase));
        var snapshot = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        if (!snapshot.GetSection("Endpoints").GetChildren().Any())
        {
            snapshot["Endpoints:Desktop:Url"] = $"http://{IPAddress.Loopback}:{WindowsHost.GetDesktopPort(configuration)}";
        }

        return snapshot;
    }

    /// <summary>Reports listener startup failures while preserving the original exception and shutdown behavior.</summary>
    /// <param name="app">The configured Web host.</param>
    /// <returns>A task that completes when the host stops.</returns>
    public static async Task RunAsync(WebApplication app)
    {
        var started = app.Lifetime.ApplicationStarted;
        try
        {
            await app.RunAsync();
        }
        catch (Exception exception) when (!started.IsCancellationRequested)
        {
            Console.Error.WriteLine(DescribeFailure(exception));
            throw;
        }
    }

    /// <summary>Classifies nested Kestrel errors without printing private configuration values.</summary>
    /// <param name="exception">The startup exception.</param>
    /// <returns>A diagnostic for the operator.</returns>
    private static string DescribeFailure(Exception exception)
    {
        for (Exception? error = exception; error is not null; error = error.InnerException)
        {
            switch (error)
            {
                case SocketException { SocketErrorCode: SocketError.AddressNotAvailable }:
                    return "A listener IP is no longer assigned to this PC. Check the network and restart Web.";
                case AddressInUseException:
                case SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse }:
                    return "A listener port is already in use. Stop the conflicting process or change the port.";
                case CryptographicException:
                case InvalidOperationException when error.Message.Contains("certificate", StringComparison.OrdinalIgnoreCase):
                    return "HTTPS certificate setup failed. Check the certificate path, password and private key.";
                case FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException:
                    return "A startup file is missing or inaccessible. Check HTTPS certificate paths and permissions.";
            }
        }

        return "Web startup failed. Check the host log for details.";
    }
}
