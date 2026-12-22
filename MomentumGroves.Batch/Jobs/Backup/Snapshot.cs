using Microsoft.Data.Sqlite;
using MomentumGroves.Repositories;
using Npgsql;
using System.Text.Json;

namespace MomentumGroves.Batch.Jobs;

internal static class Snapshot
{
    /// <summary>
    /// Checks the selected provider without initializing or migrating any live schema.
    /// </summary>
    internal static async Task ConnectAsync(bool practice, CancellationToken token)
    {
        if (practice)
        {
            using var memory = Open(":memory:", SqliteOpenMode.Memory);
            return;
        }
        await using var connection = Source();
        await connection.OpenAsync(token);
        await using var probe = new NpgsqlCommand("SELECT 1 FROM momentum_groves.appstate LIMIT 1", connection);
        await probe.ExecuteScalarAsync(token);
    }

    /// <summary>
    /// Checks the same read permissions and row security setting as the snapshot transaction.
    /// LIMIT 0 resolves every column without transferring application rows.
    /// </summary>
    internal static async Task ProbeSourceAsync(CancellationToken token)
    {
        await using var source = Source();
        await source.OpenAsync(token);
        await using var transaction = await source.BeginTransactionAsync(token);
        await using var command = new NpgsqlCommand(
            "SET TRANSACTION READ ONLY; SET LOCAL row_security = off", source, transaction);
        await command.ExecuteNonQueryAsync(token);
        foreach (string table in SupabaseBackupRepository.Tables)
        {
            command.CommandText = $"SELECT * FROM momentum_groves.{table} LIMIT 0";
            await command.ExecuteNonQueryAsync(token);
        }
        await transaction.RollbackAsync(token);
    }

    /// <summary>
    /// Records counts from the read-only source or from a fixed synthetic fixture.
    /// </summary>
    internal static async Task CreateAsync(string path, string manifest, string profile, CancellationToken token)
    {
        File.Open(path, FileMode.CreateNew).Dispose();
        Dictionary<string, long> counts;
        if (profile == "live")
        {
            await using var source = Source();
            counts = await SupabaseBackupRepository.WriteCountedSnapshotAsync(source, path, token);
        }
        else
        {
            using var db = Open(path, SqliteOpenMode.ReadWrite);
            using var seed = db.CreateCommand();
            seed.CommandText = SupabaseBackupRepository.BackupSchema +
                " INSERT INTO appstate VALUES ('demo','{}',CURRENT_TIMESTAMP);";
            seed.ExecuteNonQuery();
            counts = SupabaseBackupRepository.Tables.ToDictionary(table => table, table => table == "appstate" ? 1L : 0L);
        }
        Manifest.Capture(path, manifest, counts);
        if (profile == "fault")
        {
            File.AppendAllText(path, "simulated corruption");
        }
    }

    /// <summary>
    /// Uses the existing flat ASP.NET user secret or Windows user setting.
    /// </summary>
    internal static string? UserSetting(string key)
    {
        string? value = Environment.GetEnvironmentVariable(key.Replace(":", "__"), EnvironmentVariableTarget.User);
        if (!string.IsNullOrWhiteSpace(value))
        {
            return value;
        }
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Microsoft", "UserSecrets", "7093571f-ea5e-4374-b707-b23fa560dfeb", "secrets.json");
        using var secrets = JsonDocument.Parse(File.ReadAllText(path));
        return secrets.RootElement.TryGetProperty(key, out var item) ? item.GetString() : null;
    }

    /// <summary>
    /// Opens no connections until the calling job has completed its own prerequisites.
    /// </summary>
    internal static NpgsqlConnection Source()
    {
        string value = UserSetting("ConnectionStrings:Supabase") ?? throw new InvalidDataException();
        var settings = new NpgsqlConnectionStringBuilder(value)
        {
            IncludeErrorDetail = false,
            LogParameters = false,
            SearchPath = "momentum_groves"
        };
        if (string.IsNullOrWhiteSpace(settings.Host) || string.IsNullOrWhiteSpace(settings.Username))
        {
            throw new InvalidDataException();
        }
        if (!settings.ShouldSerialize("SSL Mode") || settings.SslMode is SslMode.Disable or SslMode.Allow or SslMode.Prefer)
        {
            settings.SslMode = SslMode.Require;
        }
        return new NpgsqlConnection(settings.ConnectionString);
    }

    /// <summary>
    /// Disables pooling so publication never moves an open SQLite database.
    /// </summary>
    internal static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = mode, Pooling = false
        }.ToString());
        db.Open();
        return db;
    }
}
