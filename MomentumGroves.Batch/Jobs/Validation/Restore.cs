using Microsoft.Data.Sqlite;
using MomentumGroves.Repositories;

namespace MomentumGroves.Batch.Jobs;

internal static class Restore
{
    /// <summary>
    /// Restores into a private, unpooled SQLite database with no filesystem destination.
    /// Process termination also releases the database if normal disposal is interrupted.
    /// </summary>
    internal static string Verify(string path, Manifest manifest, CancellationToken token, Action<string> checking)
    {
        token.ThrowIfCancellationRequested();
        checking("Check available memory for the isolated restore.");
        using var source = Snapshot.Open(path, SqliteOpenMode.ReadOnly);
        var target = Snapshot.Open(":memory:", SqliteOpenMode.Memory);
        try
        {
            source.BackupDatabase(target);
            token.ThrowIfCancellationRequested();
            manifest.VerifyDatabase(target, checking);
            foreach (string table in SupabaseBackupRepository.Tables)
            {
                checking($"Check restored records and column types in {table}.");
                Compare(source, target, table, token);
            }
            token.ThrowIfCancellationRequested();
            return $"Verified {manifest.Counts.Count} tables, relationships and {manifest.Counts.Values.Sum()} records. Temporary database closed.";
        }
        finally
        {
            try
            {
                target.Dispose();
            }
            catch
            {
                checking("Temporary database close failed. Wait for process exit before retrying.");
                throw;
            }
        }
    }

    /// <summary>
    /// Reads every value in stable row order, including nulls and SQLite storage types.
    /// Only repository table names enter SQL.
    /// </summary>
    private static void Compare(SqliteConnection source, SqliteConnection target, string table, CancellationToken token)
    {
        using var original = source.CreateCommand();
        using var restored = target.CreateCommand();
        original.CommandText = restored.CommandText = $"SELECT rowid, * FROM [{table}] ORDER BY rowid";
        using var expected = original.ExecuteReader();
        using var actual = restored.ExecuteReader();
        while (expected.Read())
        {
            token.ThrowIfCancellationRequested();
            if (!actual.Read())
            {
                throw new InvalidDataException();
            }
            for (int i = 0; i < expected.FieldCount; i++)
            {
                object value = actual[i];
                bool compatible = value switch
                {
                    DBNull => true,
                    long => actual.GetDataTypeName(i) == "INTEGER",
                    double number => actual.GetDataTypeName(i) == "REAL" && double.IsFinite(number),
                    string => actual.GetDataTypeName(i) == "TEXT",
                    _ => false
                };
                if (!compatible || !Equals(expected[i], value))
                {
                    throw new InvalidDataException();
                }
            }
        }
        if (actual.Read())
        {
            throw new InvalidDataException();
        }
    }
}
