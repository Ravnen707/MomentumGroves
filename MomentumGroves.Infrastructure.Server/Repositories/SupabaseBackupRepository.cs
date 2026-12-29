using System.Data;
using Microsoft.Data.Sqlite;
using Npgsql;

namespace MomentumGroves.Repositories;

/// <summary>
/// Copies the personal PostgreSQL tables into an independent SQLite backup.
/// </summary>
public static class SupabaseBackupRepository
{
    /// <summary>
    /// Lists the expected application tables for independent snapshot verification.
    /// </summary>
    public static IReadOnlyList<string> Tables { get; } =
        ["appstate", "customfoods", "recipes", "recipeingredients", "manualrecipeingredients", "mobilefoodimports", "servings"];

    /// <summary>
    /// Defines the same destination schema for real and disposable snapshots.
    /// </summary>
    public const string BackupSchema = """
        CREATE TABLE appstate (
            key TEXT PRIMARY KEY NOT NULL, jsonvalue TEXT NOT NULL, updatedutc TEXT NOT NULL
        );
        CREATE TABLE customfoods (
            id INTEGER PRIMARY KEY, name TEXT NOT NULL, unit TEXT NOT NULL CHECK (unit IN ('g', 'ml')),
            kcal REAL NOT NULL, protein REAL NOT NULL, carbs REAL NOT NULL, fat REAL NOT NULL, fiber REAL
        );
        CREATE TABLE recipes (
            id INTEGER PRIMARY KEY, name TEXT NOT NULL, finishedweight REAL, createdutc TEXT NOT NULL
        );
        CREATE TABLE recipeingredients (
            recipeid INTEGER NOT NULL REFERENCES recipes(id) ON DELETE CASCADE,
            foodid INTEGER NOT NULL REFERENCES customfoods(id) ON DELETE RESTRICT,
            amount REAL NOT NULL CHECK (amount > 0),
            PRIMARY KEY (recipeid, foodid)
        );
        CREATE TABLE manualrecipeingredients (
            recipeid INTEGER NOT NULL REFERENCES recipes(id) ON DELETE CASCADE,
            position INTEGER NOT NULL, name TEXT NOT NULL, unit TEXT NOT NULL CHECK (unit IN ('g', 'ml', 'pc')),
            amount REAL NOT NULL CHECK (amount > 0),
            kcal REAL NOT NULL, protein REAL NOT NULL, carbs REAL NOT NULL, fat REAL NOT NULL, fiber REAL,
            PRIMARY KEY (recipeid, position)
        );
        CREATE TABLE mobilefoodimports (
            mobileid TEXT PRIMARY KEY NOT NULL, foodid INTEGER NOT NULL REFERENCES customfoods(id)
        );
        CREATE TABLE servings (
            id INTEGER PRIMARY KEY, name TEXT NOT NULL, weight REAL NOT NULL CHECK (weight > 0),
            foodid INTEGER REFERENCES customfoods(id) ON DELETE SET NULL,
            recipeid INTEGER REFERENCES recipes(id) ON DELETE SET NULL,
            CHECK (foodid IS NULL OR recipeid IS NULL)
        );
        """;

    /// <summary>
    /// Builds and verifies a new SQLite file from a single read-only PostgreSQL snapshot.
    /// </summary>
    /// <param name="source">The unopened PostgreSQL connection from the existing connection pool.</param>
    /// <param name="path">The path of the new temporary SQLite database.</param>
    /// <param name="token">The token used to cancel the copy and verification.</param>
    /// <returns>A task that completes after the verified database has been closed.</returns>
    public static async Task WriteSnapshotAsync(NpgsqlConnection source, string path, CancellationToken token)
    {
        await WriteCountedSnapshotAsync(source, path, token);
    }

    /// <summary>
    /// Returns source counts observed in the same read-only transaction as the copy.
    /// Each count has also been checked against the destination before commit.
    /// </summary>
    /// <param name="source">Unopened PostgreSQL connection.</param>
    /// <param name="path">New temporary snapshot path.</param>
    /// <param name="token">Cancellation for the snapshot.</param>
    /// <returns>Verified counts by table.</returns>
    /// <exception cref="InvalidDataException">A row or the resulting snapshot cannot be verified.</exception>
    public static async Task<Dictionary<string, long>> WriteCountedSnapshotAsync(
        NpgsqlConnection source, string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        await source.OpenAsync(token);
        await using var snapshot = await source.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        await using var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL row_security = off", source, snapshot);
        await readOnly.ExecuteNonQueryAsync(token);

        var options = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            Pooling = false
        };
        await using var destination = new SqliteConnection(options.ToString());
        await destination.OpenAsync(token);
        var counts = await CopySnapshotAsync(snapshot, destination, token);
        await VerifySnapshotAsync(destination, token);
        return counts;
    }

    /// <summary>
    /// Copies all tables under one snapshot and commits the read transaction before the destination.
    /// </summary>
    /// <param name="snapshot">Read-only repeatable-read transaction.</param>
    /// <param name="destination">Isolated SQLite destination.</param>
    /// <param name="token">Cancellation for the snapshot.</param>
    /// <returns>Verified source row counts.</returns>
    private static async Task<Dictionary<string, long>> CopySnapshotAsync(NpgsqlTransaction snapshot,
        SqliteConnection destination, CancellationToken token)
    {
        var counts = new Dictionary<string, long>();
        await using (var transaction = (SqliteTransaction)await destination.BeginTransactionAsync(token))
        {
            await using var create = destination.CreateCommand();
            create.Transaction = transaction;
            create.CommandText = BackupSchema;
            await create.ExecuteNonQueryAsync(token);

            foreach (var table in Tables)
            {
                counts.Add(table, await CopyTableAsync(snapshot, transaction, table, token));
            }

            await snapshot.CommitAsync(token);
            await transaction.CommitAsync(token);
        }
        return counts;
    }

    /// <summary>
    /// Verifies structural integrity and relationships after commit.
    /// </summary>
    /// <param name="destination">Isolated SQLite destination.</param>
    /// <param name="token">Cancellation for the snapshot.</param>
    /// <returns>The integrity checks.</returns>
    /// <exception cref="InvalidDataException">SQLite reports damage or missing relationships.</exception>
    private static async Task VerifySnapshotAsync(SqliteConnection destination, CancellationToken token)
    {
        await using var verify = destination.CreateCommand();
        verify.CommandText = "PRAGMA integrity_check";
        if (!string.Equals(await verify.ExecuteScalarAsync(token) as string, "ok", StringComparison.Ordinal))
        {
            throw new InvalidDataException("SQLite backup integrity check failed.");
        }

        verify.CommandText = "PRAGMA foreign_key_check";
        if (await verify.ExecuteScalarAsync(token) is not null)
        {
            throw new InvalidDataException("SQLite backup foreign key check failed.");
        }
    }

    /// <summary>
    /// Streams one table into SQLite and checks that every row read was written.
    /// </summary>
    /// <param name="snapshot">The active read-only PostgreSQL snapshot.</param>
    /// <param name="transaction">The transaction writing the new SQLite database.</param>
    /// <param name="table">A table from the backup's fixed table list.</param>
    /// <param name="token">The token used to cancel the transfer.</param>
    /// <returns>A task that completes when the table's row count has been verified.</returns>
    private static async Task<long> CopyTableAsync(NpgsqlTransaction snapshot, SqliteTransaction transaction, string table,
        CancellationToken token)
    {
        await using var select = new NpgsqlCommand($"SELECT * FROM momentum_groves.{table}", snapshot.Connection, snapshot);
        await using var rows = await select.ExecuteReaderAsync(token);
        await using var insert = transaction.Connection!.CreateCommand();
        insert.Transaction = transaction;
        var columns = Enumerable.Range(0, rows.FieldCount).Select(index => "\"" + rows.GetName(index).Replace("\"", "\"\"") + "\"");
        var values = Enumerable.Range(0, rows.FieldCount).Select(index => "$value" + index).ToArray();
        insert.CommandText = $"INSERT INTO {table} ({string.Join(", ", columns)}) VALUES ({string.Join(", ", values)})";
        var parameters = values.Select(name => insert.Parameters.AddWithValue(name, DBNull.Value)).ToArray();
        await insert.PrepareAsync(token);

        long rowCount = 0;
        while (await rows.ReadAsync(token))
        {
            token.ThrowIfCancellationRequested();
            BindRow(rows, parameters, table);

            await insert.ExecuteNonQueryAsync(token);
            rowCount++;
        }

        await using var count = transaction.Connection.CreateCommand();
        count.Transaction = transaction;
        count.CommandText = $"SELECT COUNT(*) FROM {table}";
        if (!Equals(await count.ExecuteScalarAsync(token), rowCount))
        {
            throw new InvalidDataException($"SQLite backup row count did not match the snapshot for {table}.");
        }
        return rowCount;
    }

    /// <summary>
    /// Copies a row without letting SQLite silently turn NaN into a missing value.
    /// </summary>
    /// <param name="rows">Reader positioned on a source row.</param>
    /// <param name="parameters">Prepared destination parameters in source order.</param>
    /// <param name="table">Fixed application table name.</param>
    /// <exception cref="InvalidDataException">A value cannot be represented faithfully.</exception>
    private static void BindRow(NpgsqlDataReader rows, SqliteParameter[] parameters, string table)
    {
        for (var index = 0; index < parameters.Length; index++)
        {
            var value = rows.GetValue(index);
            if (value is double number && double.IsNaN(number))
            {
                throw new InvalidDataException($"SQLite cannot preserve a NaN value in {table}.");
            }

            parameters[index].Value = value;
        }
    }
}
