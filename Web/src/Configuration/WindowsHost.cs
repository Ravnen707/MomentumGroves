using System.Net;
using MomentumGroves.Helper;
using MomentumGroves.Service;

namespace MomentumGroves.Configuration;

internal static class WindowsHost
{
    private static readonly IConfiguration Defaults = LoadDefaults();

    /// <summary>
    /// Reads the public Windows defaults packaged with the executable for installations without a profile.
    /// </summary>
    /// <returns>The default settings for locating and starting the desktop host.</returns>
    private static IConfiguration LoadDefaults()
    {
        using var stream = typeof(WindowsHost).Assembly.GetManifestResourceStream("WindowsHost.defaults")
                           ?? throw new InvalidOperationException("Windows host defaults are missing.");
        using var reader = new StreamReader(stream);
        var settings = DotEnvLoader.ReadSettings(reader.ReadToEnd().Split('\n'));
        return new ConfigurationBuilder().AddInMemoryCollection(settings.Select(pair => new KeyValuePair<string,
            string?>(pair.Key, pair.Value))).Build();
    }

    /// <summary>
    /// Resolves the same profile for the host and update worker before loading private provider settings.
    /// </summary>
    /// <returns>The Web profile beneath the current user's local application data directory.</returns>
    /// <exception cref="InvalidOperationException">The profile location is unavailable or unsafe.</exception>
    public static string GetProfilePath()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(local))
        {
            throw new InvalidOperationException("Windows Local AppData is unavailable.");
        }

        const string key = "WindowsHost__ApplicationFolder";
        var defaultFolder = Defaults[key]!;
        var path = Path.Combine(local, defaultFolder, "Web", ".env");
        var folder = Environment.GetEnvironmentVariable(key) ?? defaultFolder;
        if (File.Exists(path))
        {
            var setting = DotEnvLoader.ReadSettings(File.ReadLines(path))
                .LastOrDefault(pair => pair.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
            folder = setting.Value ?? folder;
        }

        if (string.IsNullOrWhiteSpace(folder) || folder != folder.Trim() || folder.EndsWith('.') ||
            folder.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new InvalidOperationException("WindowsHost__ApplicationFolder must be a single folder name.");
        }

        return Path.Combine(local, folder, "Web");
    }

    /// <summary>
    /// Holds exclusive access to the Windows profile until the local server finishes shutting down.
    /// </summary>
    /// <returns>Zero after orderly shutdown or a nonzero exit code for a startup failure.</returns>
    internal static async Task<int> RunAsync()
    {
        var stage = "opening the local user profile";
        try
        {
            var root = Directory.CreateDirectory(GetProfilePath()).FullName;
            stage = "locking the profile. Check whether MomentumGroves is already running";
            using var instance = LockProfile(root);
            var installer = new WebInstaller();
            installer.CheckStartup(root);
            stage = "loading the profile configuration";
            var launchDirectory = Directory.GetCurrentDirectory();
            Directory.SetCurrentDirectory(AppContext.BaseDirectory);
            DotEnvLoader.Load(Path.Combine(root, ".env"));
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ContentRootPath = root,
                WebRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot"),
                EnvironmentName = Environments.Production
            });
            var desktopPort = ConfigureListeners(builder);
            builder.Services.AddApplicationServices();
            builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromMinutes(2));
            builder.Services.AddSingleton(installer);
            builder.Services.AddSingleton<WebReleaseSource>();
            builder.Services.AddSingleton<WebUpdateService>();
            var app = builder.Build();
            stage = "initializing the database. Check provider settings and connectivity";
            var problem = PrepareStorage(app, launchDirectory);
            if (problem is not null)
            {
                return Fail($"{problem} See Windows.md before continuing.");
            }

            app.InitializeApplicationDatabase();
            Directory.CreateDirectory(Path.Combine(root, "TrainingImages"));
            app.UseApplicationMiddleware();
            app.OpenBrowserOnStartup($"http://localhost:{desktopPort}");
            var updates = app.Services.GetRequiredService<WebUpdateService>();
            app.Lifetime.ApplicationStarted.Register(updates.Started);
            stage =
                $"starting the server. Check port {desktopPort}, other running instances and any HTTPS certificate settings";
            Console.WriteLine("MomentumGroves Web - press Ctrl+C in this window to stop the server.");
            await app.RunAsync();
            await updates.CloseAsync();
            return 0;
        }
        catch (Exception exception)
        {
            return Fail($"MomentumGroves failed while {stage} ({exception.GetType().Name}).");
        }
    }

    /// <summary>
    /// Serializes instance acquisition with the helper's directory replacement window.
    /// </summary>
    /// <param name="root">Private profile shared across installed versions.</param>
    /// <returns>The profile lock held until the host exits.</returns>
    private static FileStream LockProfile(string root)
    {
        using var gate = WebInstaller.Gate(root);
        return File.Open(Path.Combine(root, "instance.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite,
            FileShare.None);
    }

    /// <summary>
    /// Initializes personal databases only for a fresh SQLite profile and prevents implicit provider fallback.
    /// </summary>
    /// <param name="app">The production host with the effective provider configuration.</param>
    /// <param name="launchDirectory">The original working directory to check for development data.</param>
    /// <returns>A recovery message when startup must stop, otherwise null.</returns>
    private static string? PrepareStorage(WebApplication app, string launchDirectory)
    {
        var root = app.Environment.ContentRootPath;
        var mode = app.Configuration["WebStorage"];
        var cloud = !string.IsNullOrWhiteSpace(app.Configuration.GetConnectionString("Supabase"));
        var cloudMarker = Path.Combine(root, "supabase.configured");
        if (mode == "Supabase" && cloud)
        {
            if (!File.Exists(cloudMarker))
            {
                File.Open(cloudMarker, FileMode.CreateNew).Dispose();
            }

            return null;
        }

        if (cloud || mode is not (null or "NewSQLite" or "ExistingSQLite") ||
            (mode is null && File.Exists(cloudMarker)))
        {
            return "Check WebStorage and ConnectionStrings__Supabase. No provider switch was made.";
        }

        return PrepareLocalStorage(app, launchDirectory, mode, cloudMarker);
    }

    /// <summary>
    /// Checks for existing data before creating local databases and the SQLite marker.
    /// </summary>
    /// <param name="app">The configured Web application.</param>
    /// <param name="launchDirectory">The original working directory.</param>
    /// <param name="mode">The selected local storage mode.</param>
    /// <param name="cloudMarker">The profile marker for earlier cloud use.</param>
    /// <returns>A setup error or null if local storage is ready.</returns>
    private static string? PrepareLocalStorage(WebApplication app, string launchDirectory, string? mode,
        string cloudMarker)
    {
        var root = app.Environment.ContentRootPath;
        var setup = app.Services.GetRequiredService<DatabaseInitializationService>();
        var status = setup.GetStatus();
        var marker = Path.Combine(root, "sqlite.initialized");
        if (status.RequiresLocalSetup)
        {
            string[] directories =
            [
                Path.Combine(root, "Backups"), Path.Combine(root, "TrainingImages"), Path.Combine(root, "src", "Data")
            ];
            if (mode == "ExistingSQLite" || !status.MomentumMissing || !status.FoodsMissing || File.Exists(marker) ||
                File.Exists(cloudMarker) ||
                directories.Any(path => Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any()))
            {
                return
                    "Existing profile detected. Restore the complete SQLite pair or check the provider configuration.";
            }

            if (mode is null && HasDevelopmentData(launchDirectory))
            {
                return
                    "Development data detected. Choose a transfer plan or explicitly select NewSQLite for a separate profile.";
            }

            setup.InitializeLocalDatabases();
        }

        if (!File.Exists(marker))
        {
            File.Open(marker, FileMode.CreateNew).Dispose();
        }

        return null;
    }

    /// <summary>
    /// Looks for existing Web data near the executable, launch directory and common checkout locations without reading credentials.
    /// </summary>
    /// <param name="launchDirectory">The working directory supplied by the launching process.</param>
    /// <returns>True when a known checkout contains private settings, personal databases or backups.</returns>
    private static bool HasDevelopmentData(string launchDirectory)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var applicationFolder = Defaults["WindowsHost__ApplicationFolder"]!;
        string[] locations =
        [
            launchDirectory, AppContext.BaseDirectory, Path.Combine(home, applicationFolder),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), applicationFolder),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), applicationFolder),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GitHub", applicationFolder),
            Path.Combine(home, "source", "repos", applicationFolder),
            Path.Combine(home, "RiderProjects", applicationFolder)
        ];
        foreach (var location in locations)
        {
            for (var directory = new DirectoryInfo(location); directory is not null; directory = directory.Parent)
            {
                var web = directory.Name.Equals("Web", StringComparison.OrdinalIgnoreCase)
                    ? directory.FullName
                    : Path.Combine(directory.FullName, "Web");
                if (File.Exists(Path.Combine(web, "MomentumGroves.csproj")) &&
                    (File.Exists(Path.Combine(web, ".env")) || Directory.Exists(Path.Combine(web, "Backups")) ||
                     File.Exists(Path.Combine(web, "src", "Data", "momentum.db")) ||
                     File.Exists(Path.Combine(web, "src", "Data", "food_and_recipes.db"))))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Pins desktop traffic to loopback and allows only the configured port-filtered mobile HTTPS listener.
    /// </summary>
    /// <param name="builder">The host builder containing the user's Kestrel settings.</param>
    /// <returns>The validated desktop listener port.</returns>
    /// <exception cref="InvalidOperationException">An endpoint could bypass the local or mobile access boundary.</exception>
    private static int ConfigureListeners(WebApplicationBuilder builder)
    {
        var configuration = builder.Configuration;
        var desktopPort = GetDesktopPort(configuration);
        configuration["Kestrel:Endpoints:Desktop:Url"] = $"http://{IPAddress.Loopback}:{desktopPort}";
        configuration["preferHostingUrls"] = "false";
        foreach (var endpoint in configuration.GetSection("Kestrel:Endpoints").GetChildren())
        {
            if (endpoint.Key.Equals("Desktop", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!endpoint.Key.Equals("MobileSync", StringComparison.OrdinalIgnoreCase) ||
                !Uri.TryCreate(endpoint["Url"], UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps ||
                url.Port == 0 || url.Port != configuration.GetValue<int?>("MobileSync:Port") ||
                !IPAddress.TryParse(url.Host, out var address) || !IsPrivateAddress(address))
            {
                throw new InvalidOperationException("Invalid mobile synchronization endpoint.");
            }

            configuration["Kestrel:Endpoints:MobileSync:Url"] =
                new UriBuilder(Uri.UriSchemeHttps, address.ToString(), url.Port).Uri.GetLeftPart(UriPartial.Authority);
        }

        builder.WebHost.ConfigureKestrel(options =>
            options.Configure(configuration.GetSection("Kestrel"), reloadOnChange: false));
        return desktopPort;
    }

    /// <summary>
    /// Validates the desktop origin before configuring the loopback listener.
    /// </summary>
    /// <param name="configuration">The selected profile settings.</param>
    /// <returns>The port for desktop requests.</returns>
    /// <exception cref="InvalidOperationException">The configured address is not a local HTTP origin.</exception>
    private static int GetDesktopPort(IConfiguration configuration)
    {
        var desktopUrl = configuration["WindowsHost:DesktopUrl"] ?? Defaults["WindowsHost__DesktopUrl"];
        if (!Uri.TryCreate(desktopUrl, UriKind.Absolute, out var desktop) || desktop.Scheme != Uri.UriSchemeHttp ||
            desktop.Host != IPAddress.Loopback.ToString() || desktop.Port == 0 || desktop.UserInfo.Length != 0 ||
            desktop.PathAndQuery != "/" || desktop.Fragment.Length != 0)
        {
            throw new InvalidOperationException("Invalid WindowsHost__DesktopUrl loopback endpoint.");
        }

        return desktop.Port;
    }

    /// <summary>
    /// Allows specific private LAN addresses while excluding wildcard and public listeners.
    /// </summary>
    /// <param name="address">The literal synchronization interface address.</param>
    /// <returns>True for a private IPv4 or unique local IPv6 address.</returns>
    private static bool IsPrivateAddress(IPAddress address)
    {
        return address.IsIPv6UniqueLocal ||
               address.GetAddressBytes() is [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _];
    }

    /// <summary>
    /// Keeps startup diagnostics visible when the executable is opened from Explorer.
    /// </summary>
    /// <param name="message">A user-facing diagnostic without configuration values.</param>
    /// <returns>The process failure code.</returns>
    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        if (!Console.IsInputRedirected)
        {
            Console.Error.WriteLine("Press Enter to close.");
            Console.ReadLine();
        }

        return 1;
    }
}