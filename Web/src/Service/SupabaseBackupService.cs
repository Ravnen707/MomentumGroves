using MomentumGroves.Data;
using MomentumGroves.Repositories;

namespace MomentumGroves.Service;

/// <summary>
/// Schedules and publishes a local backup of the configured Supabase database.
/// </summary>
/// <param name="database">The existing personal database configuration and connection pool.</param>
/// <param name="environment">The host environment containing the backup directory.</param>
/// <param name="logger">The application logger for backup outcomes.</param>
internal sealed class SupabaseBackupService(
    PersonalDatabase database,
    IWebHostEnvironment environment,
    ILogger<SupabaseBackupService> logger) : BackgroundService
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromHours(24);
    private readonly string _backupPath = Path.Combine(environment.ContentRootPath, "Backups", "momentum-backup.db");

    /// <summary>
    /// Creates a missing or overdue backup and refreshes it while Supabase is configured.
    /// </summary>
    /// <param name="stoppingToken">The token signaled when the application shuts down.</param>
    /// <returns>A task that runs until shutdown or completes immediately in standalone mode.</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!database.UsesPostgres)
        {
            return;
        }

        var delay = TimeSpan.Zero;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(delay, stoppingToken);
                delay = TimeUntilRefresh();
                if (delay == TimeSpan.Zero)
                {
                    await RefreshAsync(stoppingToken);
                    delay = TimeUntilRefresh();
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Supabase SQLite backup failed at {BackupPath}", _backupPath);
                delay = RefreshInterval;
            }
        }
    }

    /// <summary>
    /// Determines when the published backup reaches the refresh interval.
    /// </summary>
    /// <returns>The delay until refresh, or zero when no current backup exists.</returns>
    private TimeSpan TimeUntilRefresh()
    {
        var remaining = File.GetLastWriteTimeUtc(_backupPath) + RefreshInterval - DateTime.UtcNow;
        return TimeSpan.FromTicks(Math.Clamp(remaining.Ticks, 0, RefreshInterval.Ticks));
    }

    /// <summary>
    /// Serializes backup publishers and replaces the previous file only after verification.
    /// </summary>
    /// <param name="token">The token used to cancel the snapshot before publication.</param>
    /// <returns>A task that completes after publishing or finding a recently refreshed backup.</returns>
    private async Task RefreshAsync(CancellationToken token)
    {
        var directory = Path.GetDirectoryName(_backupPath)!;
        Directory.CreateDirectory(directory);
        using var backupLock = new FileStream(_backupPath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite,
            FileShare.None);
        if (TimeUntilRefresh() > TimeSpan.Zero)
        {
            return;
        }

        var temporaryPath = Path.Combine(directory, $"momentum-backup-{Guid.NewGuid():N}.tmp");
        try
        {
            await using var source = database.CreatePostgresConnection();
            await SupabaseBackupRepository.WriteSnapshotAsync(source, temporaryPath, token);
            token.ThrowIfCancellationRequested();
            File.SetLastWriteTimeUtc(temporaryPath, DateTime.UtcNow);
            File.Move(temporaryPath, _backupPath, overwrite: true);
            logger.LogInformation("Supabase SQLite backup completed at {BackupPath}", _backupPath);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }
}