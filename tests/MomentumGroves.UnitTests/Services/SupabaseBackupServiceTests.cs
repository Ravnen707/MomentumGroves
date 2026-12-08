using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MomentumGroves.Configuration;

namespace MomentumGroves.Tests.Services;

[TestFixture]
public sealed class SupabaseBackupServiceTests : DatabaseServiceTests
{
    /// <summary>
    /// Checks that the registered background worker completes without creating a standalone backup.
    /// </summary>
    /// <returns>A task that completes after the worker finishes.</returns>
    [Test]
    public async Task StartAsync_Standalone_CompletesWithoutCreatingBackupDirectory()
    {
        await using var services = CreateServices();
        var worker = services.GetServices<IHostedService>().OfType<BackgroundService>().Single();

        await worker.StartAsync(default);
        await worker.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.That(Directory.Exists(Path.Combine(Environment.ContentRootPath, "Backups")), Is.False);
    }

    /// <summary>
    /// Checks that a fresh cloud backup survives worker startup and cancellation without a database connection.
    /// </summary>
    /// <returns>A task that completes after the worker shuts down.</returns>
    [Test]
    public async Task StopAsync_FreshBackup_PreservesExistingFile()
    {
        var directory = Path.Combine(Environment.ContentRootPath, "Backups");
        Directory.CreateDirectory(directory);
        var backup = Path.Combine(directory, "momentum-backup.db");
        await File.WriteAllTextAsync(backup, "existing backup");
        await using var services = CreateServices("Host=127.0.0.1;Port=1;Database=unused_test;Username=unused_test");
        var worker = services.GetServices<IHostedService>().OfType<BackgroundService>().Single();

        await worker.StartAsync(default);
        using var shutdownTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await worker.StopAsync(shutdownTimeout.Token);

        Assert.That(worker.ExecuteTask!.IsCompleted, Is.True);
        Assert.That(worker.ExecuteTask.IsFaulted, Is.False);
        Assert.That(await File.ReadAllTextAsync(backup), Is.EqualTo("existing backup"));
        Assert.That(Directory.EnumerateFiles(directory), Is.EquivalentTo(new[] { backup }));
    }

    /// <summary>
    /// Builds the application registrations using only the fixture's environment and supplied configuration.
    /// </summary>
    /// <param name="connectionString">The optional test-only cloud connection settings.</param>
    /// <returns>The provider containing the registered backup worker.</returns>
    private ServiceProvider CreateServices(string? connectionString = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IWebHostEnvironment>(Environment);
        services.AddSingleton(TestHttp.Configuration(("ConnectionStrings:Supabase", connectionString)));
        services.AddApplicationServices();
        return services.BuildServiceProvider();
    }
}
