using Microsoft.Data.Sqlite;
using MomentumGroves.Data.Migrations;
using Npgsql;

namespace MomentumGroves.Data;

/// <summary>
/// Handles the command for migrating personal SQLite snapshots to PostgreSQL.
/// </summary>
internal static class SqliteDataMigration
{
    /// <summary>
    /// Runs the migration and rolls back the transaction in dry-run mode.
    /// </summary>
    /// <param name="args">The source directory option and either dry-run or apply mode.</param>
    /// <param name="configuration">The application configuration containing the Supabase connection string.</param>
    /// <returns>Zero on success, one on migration failure, or two for invalid arguments.</returns>
    internal static int Run(string[] args, IConfiguration configuration)
    {
        if (args.Length != 3 || args[0] != "--source" || args[2] is not ("--dry-run" or "--apply"))
        {
            Console.Error.WriteLine("Usage: migrate-sqlite --source <SQLite snapshot directory> --dry-run|--apply");
            return 2;
        }

        var migration = new SqliteSnapshotTransfer();
        var apply = args[2] == "--apply";
        try
        {
            migration.Transfer(args[1], configuration.GetConnectionString("Supabase"), apply);
            Console.WriteLine(apply ? "Migration committed." : "Dry run validated and rolled back.");
            return 0;
        }
        catch (SqliteException exception)
        {
            Console.Error.WriteLine(
                $"Could not read SQLite source {migration.SourceContext} (SQLite error {exception.SqliteExtendedErrorCode}). " +
                "Check that the snapshot is readable and contains the expected tables and columns.");
        }
        catch (PostgresException exception)
        {
            Console.Error.WriteLine($"Migration failed with PostgreSQL SQLSTATE {exception.SqlState}.");
        }
        catch (InvalidOperationException exception)
            when (exception.Source == typeof(SqliteDataMigration).Assembly.GetName().Name)
        {
            Console.Error.WriteLine(exception.Message);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Migration failed ({exception.GetType().Name}). Check the source snapshots and " +
                                    "destination configuration.");
        }

        return 1;
    }
}