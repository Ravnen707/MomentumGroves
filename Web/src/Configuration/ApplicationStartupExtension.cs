using MomentumGroves.Data;

namespace MomentumGroves.Configuration;

internal static class ApplicationStartupExtension
{
    /// <summary>
    /// Initializes the configured PostgreSQL schema before the web host starts.
    /// </summary>
    /// <param name="app">The application whose database is initialized.</param>
    /// <exception cref="InvalidOperationException">The Testing environment is configured to use PostgreSQL.</exception>
    internal static void InitializeApplicationDatabase(this WebApplication app)
    {
        var database = app.Services.GetRequiredService<PersonalDatabase>();
        if (app.Environment.IsEnvironment("Testing") && database.UsesPostgres)
        {
            throw new InvalidOperationException("The Testing environment requires local SQLite storage.");
        }

        database.InitializePostgres();
    }

    /// <summary>
    /// Registers the browser launch for interactive web startup.
    /// </summary>
    /// <param name="app">The application whose startup event opens the browser.</param>
    /// <param name="browserUrl">The local browser address for this host.</param>
    internal static void OpenBrowserOnStartup(this WebApplication app, string browserUrl = "http://localhost:5000")
    {
        if (!app.Environment.IsEnvironment("Testing"))
        {
            app.Lifetime.ApplicationStarted.Register(() =>
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = browserUrl,
                        UseShellExecute = true
                    });
                }
                catch (Exception exception) when (exception is System.ComponentModel.Win32Exception
                                                      or InvalidOperationException)
                {
                    Console.Error.WriteLine($"Browser launch failed. Open {browserUrl} manually.");
                }
            });
        }
    }
}