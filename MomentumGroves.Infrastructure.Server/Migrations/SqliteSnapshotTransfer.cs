using System.Data;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using MomentumGroves.Models;
using Npgsql;

namespace MomentumGroves.Data.Migrations;

/// <summary>
/// Transfers personal data from read-only SQLite snapshots into an empty PostgreSQL destination.
/// </summary>
internal sealed class SqliteSnapshotTransfer
{
    private static readonly SqliteMigrationTable State = new("AppState", "Key, JsonValue, UpdatedUtc",
        [DbType.String, DbType.String, DbType.String]);

    private static readonly SqliteMigrationTable[] Library =
    [
        new("CustomFoods", "Id, Name, Unit, Kcal, Protein, Carbs, Fat, Fiber",
        [
            DbType.Int64, DbType.String, DbType.String, DbType.Double, DbType.Double, DbType.Double, DbType.Double,
            DbType.Double
        ]),
        new("Recipes", "Id, Name, FinishedWeight, CreatedUtc", [
            DbType.Int64, DbType.String, DbType.Double,
            DbType.String
        ]),
        new("RecipeIngredients", "RecipeId, FoodId, Amount", [DbType.Int64, DbType.Int64, DbType.Double]),
        new("ManualRecipeIngredients", "RecipeId, Position, Name, Unit, Amount, Kcal, Protein, Carbs, Fat, Fiber",
        [
            DbType.Int64, DbType.Int32, DbType.String, DbType.String, DbType.Double, DbType.Double, DbType.Double,
            DbType.Double, DbType.Double, DbType.Double
        ], Optional: true),
        new("Servings", "Id, Name, Weight, FoodId, RecipeId",
            [DbType.Int64, DbType.String, DbType.Double, DbType.Int64, DbType.Int64], Optional: true),
        new("MobileFoodImports", "MobileId, FoodId", [DbType.String, DbType.Int64], Optional: true)
    ];

    internal string SourceContext { get; private set; } = PersonalDatabase.StateFile;

    /// <summary>
    /// Validates and transfers the available SQLite snapshots in one PostgreSQL transaction.
    /// </summary>
    /// <param name="directory">The directory containing the source snapshots.</param>
    /// <param name="connectionString">The configured PostgreSQL connection string.</param>
    /// <param name="apply">Whether to commit the migration. A dry run rolls back the transaction.</param>
    /// <exception cref="InvalidOperationException">No SQLite snapshots exist or the destination contains data.</exception>
    internal void Transfer(string directory, string? connectionString, bool apply)
    {
        using var database = new PersonalDatabase(directory, connectionString);
        SourceContext = PersonalDatabase.StateFile;
        using var state = OpenSource(directory, PersonalDatabase.StateFile);
        SourceContext = PersonalDatabase.LibraryFile;
        using var library = OpenSource(directory, PersonalDatabase.LibraryFile);
        if (state is null && library is null)
        {
            throw new InvalidOperationException("No personal SQLite databases were found in the source directory.");
        }

        using var destination = database.OpenPostgres();
        using var transaction = destination.BeginTransaction();
        ValidateDestination(destination, transaction);
        CopyState(state, transaction);
        CopyLibrary(library, transaction);

        if (apply)
        {
            transaction.Commit();
        }
        else
        {
            transaction.Rollback();
        }
    }

    /// <summary>
    /// Initializes and locks the PostgreSQL tables, then checks that they are empty.
    /// </summary>
    /// <param name="destination">The PostgreSQL connection where the data will be copied.</param>
    /// <param name="transaction">The transaction that retains the locks for the duration of the transfer.</param>
    /// <exception cref="InvalidOperationException">A destination table already contains rows.</exception>
    private static void ValidateDestination(NpgsqlConnection destination, NpgsqlTransaction transaction)
    {
        PersonalDatabase.InitializePostgres(destination, transaction);
        PersonalDatabase.Execute(destination, transaction, """
                                                           LOCK TABLE AppState, CustomFoods, MobileFoodImports, Recipes,
                                                               RecipeIngredients, ManualRecipeIngredients, Servings IN ACCESS EXCLUSIVE MODE;
                                                           """);

        var occupied = Library.Prepend(State).FirstOrDefault(table => Count(destination, transaction, table.Name) != 0);
        if (occupied is not null)
        {
            throw new InvalidOperationException($"The destination already contains rows in {occupied.Name}.");
        }
    }

    /// <summary>
    /// Copies application state if the SQLite state database is present.
    /// </summary>
    /// <param name="state">The read-only state connection, or null when the file is absent.</param>
    /// <param name="transaction">The PostgreSQL migration transaction.</param>
    private void CopyState(SqliteConnection? state, NpgsqlTransaction transaction)
    {
        if (state is null)
        {
            return;
        }

        SourceContext = $"{PersonalDatabase.StateFile}, table {State.Name}";
        using var snapshot = state.BeginTransaction(deferred: true);
        Copy(State, snapshot, transaction);
    }

    /// <summary>
    /// Copies the food and recipe tables from one read snapshot and advances their PostgreSQL identities.
    /// </summary>
    /// <param name="library">The read-only library connection, or null when the file is absent.</param>
    /// <param name="transaction">The PostgreSQL migration transaction.</param>
    private void CopyLibrary(SqliteConnection? library, NpgsqlTransaction transaction)
    {
        if (library is null)
        {
            return;
        }

        SourceContext = PersonalDatabase.LibraryFile;
        using var snapshot = library.BeginTransaction(deferred: true);
        foreach (var table in Library)
        {
            SourceContext = $"{PersonalDatabase.LibraryFile}, table {table.Name}";
            Copy(table, snapshot, transaction);
        }

        SourceContext = $"{PersonalDatabase.LibraryFile}, identity for CustomFoods";
        RestartIdentity(snapshot, transaction, "CustomFoods");
        SourceContext = $"{PersonalDatabase.LibraryFile}, identity for Recipes";
        RestartIdentity(snapshot, transaction, "Recipes");
        if (HasTable(snapshot, "Servings"))
        {
            SourceContext = $"{PersonalDatabase.LibraryFile}, identity for Servings";
            RestartIdentity(snapshot, transaction, "Servings");
        }
    }

    /// <summary>
    /// Opens an existing source file in read-only mode and returns null if the file is absent.
    /// </summary>
    /// <param name="directory">The directory containing the SQLite snapshots.</param>
    /// <param name="filename">The requested filename.</param>
    /// <returns>The open, read-only SQLite snapshot connection.</returns>
    private static SqliteConnection? OpenSource(string directory, string filename)
    {
        var path = Path.Combine(directory, filename);
        if (!File.Exists(path))
        {
            Console.WriteLine($"Source {filename} is absent.");
            return null;
        }

        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Checks whether the named table exists in the source snapshot.
    /// </summary>
    /// <param name="snapshot">The transaction holding the SQLite read snapshot.</param>
    /// <param name="table">The table involved in the operation.</param>
    /// <returns>True when the source snapshot contains the named table.</returns>
    private static bool HasTable(SqliteTransaction snapshot, string table)
    {
        using var command = snapshot.Connection!.CreateCommand();
        command.Transaction = snapshot;
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=@name COLLATE NOCASE";
        command.Parameters.AddWithValue("@name", table);
        return command.ExecuteScalar() is not null;
    }

    /// <summary>
    /// Copies a source table with its original IDs and verifies the destination row count.
    /// </summary>
    /// <param name="table">The table involved in the operation.</param>
    /// <param name="snapshot">The transaction holding the SQLite read snapshot.</param>
    /// <param name="transaction">The transaction that contains the database operation.</param>
    private static void Copy(SqliteMigrationTable table, SqliteTransaction snapshot, NpgsqlTransaction transaction)
    {
        if (table.Optional && !HasTable(snapshot, table.Name))
        {
            Console.WriteLine($"Optional source table {table.Name} is absent.");
            return;
        }

        using var select = snapshot.Connection!.CreateCommand();
        select.Transaction = snapshot;
        select.CommandText = $"SELECT {GetSourceColumns(select, table)} FROM {table.Name}";
        var expected = Count(snapshot.Connection, snapshot, table.Name);
        using var rows = select.ExecuteReader();
        using var insert = transaction.Connection!.CreateCommand();
        insert.Transaction = transaction;
        ConfigureInsert(insert, table);
        var copied = InsertRows(rows, insert, table.Types);

        if (copied != expected || Count(transaction.Connection, transaction, table.Name) != expected)
        {
            throw new InvalidOperationException($"Row count verification failed for {table.Name}.");
        }

        Console.WriteLine($"{table.Name}: {copied} rows verified.");
    }

    /// <summary>
    /// Resolves the SQLite columns to read, including a timestamp for legacy recipes.
    /// </summary>
    /// <param name="command">The command used to inspect the source schema within the read snapshot.</param>
    /// <param name="table">The table whose columns are being selected.</param>
    /// <returns>The SQLite select list in destination column order.</returns>
    private static string GetSourceColumns(SqliteCommand command, SqliteMigrationTable table)
    {
        if (table.Name == "Recipes")
        {
            command.CommandText = "SELECT 1 FROM pragma_table_info('Recipes') WHERE name = 'CreatedUtc' COLLATE NOCASE";
            if (command.ExecuteScalar() is null)
            {
                return $"Id, Name, FinishedWeight, '{PersonalDatabase.LegacyRecipeCreatedUtc}'";
            }
        }

        return table.Columns;
    }

    /// <summary>
    /// Sets up the insert statement and typed parameters for the destination table.
    /// </summary>
    /// <param name="insert">The PostgreSQL command to configure.</param>
    /// <param name="table">The destination table and its ordered column definitions.</param>
    private static void ConfigureInsert(NpgsqlCommand insert, SqliteMigrationTable table)
    {
        var placeholders = Enumerable.Range(1, table.Types.Length).Select(index => "$" + index);
        insert.CommandText = $"INSERT INTO {table.Name} ({table.Columns}) VALUES ({string.Join(", ", placeholders)})";
        foreach (var type in table.Types)
        {
            insert.Parameters.Add(new NpgsqlParameter { DbType = type });
        }
    }

    /// <summary>
    /// Streams SQLite rows into PostgreSQL using the existing insert parameters.
    /// </summary>
    /// <param name="rows">The reader over the SQLite snapshot rows.</param>
    /// <param name="insert">The prepared parameter layout and insert statement for the destination table.</param>
    /// <param name="types">The ordered destination column types.</param>
    /// <returns>The number of rows inserted.</returns>
    private static long InsertRows(SqliteDataReader rows, NpgsqlCommand insert, DbType[] types)
    {
        long copied = 0;
        while (rows.Read())
        {
            for (var index = 0; index < types.Length; index++)
            {
                insert.Parameters[index].Value = ReadValue(rows, index, types[index]);
            }

            copied += insert.ExecuteNonQuery();
        }

        return copied;
    }

    /// <summary>
    /// Reads a SQLite value using the type expected by the PostgreSQL insert.
    /// </summary>
    /// <param name="row">The reader positioned on the current source row.</param>
    /// <param name="index">The zero-based source column index.</param>
    /// <param name="type">The type of the matching destination column.</param>
    /// <returns>The typed column value or <see cref="DBNull.Value"/> for SQL null.</returns>
    private static object ReadValue(SqliteDataReader row, int index, DbType type)
    {
        return row.IsDBNull(index)
            ? DBNull.Value
            : type switch
            {
                DbType.Int32 => row.GetInt32(index),
                DbType.Int64 => row.GetInt64(index),
                DbType.Double => row.GetDouble(index),
                _ => row.GetString(index)
            };
    }

    /// <summary>
    /// Counts the rows in a source or destination table within its transaction.
    /// </summary>
    /// <param name="connection">The connection used for the database operation.</param>
    /// <param name="transaction">The transaction that contains the database operation.</param>
    /// <param name="table">The table involved in the operation.</param>
    /// <returns>The number of rows in the table.</returns>
    private static long Count(DbConnection connection, DbTransaction transaction, string table)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT COUNT(*) FROM {table}";
        return (long)command.ExecuteScalar()!;
    }

    /// <summary>
    /// Sets the next PostgreSQL identity value above both the highest copied ID and SQLite's saved sequence.
    /// </summary>
    /// <param name="snapshot">The transaction holding the SQLite read snapshot.</param>
    /// <param name="transaction">The transaction that contains the database operation.</param>
    /// <param name="table">The table involved in the operation.</param>
    private static void RestartIdentity(SqliteTransaction snapshot, NpgsqlTransaction transaction, string table)
    {
        using var maximum = snapshot.Connection!.CreateCommand();
        maximum.Transaction = snapshot;
        maximum.CommandText = $"SELECT COALESCE(MAX(Id), 0) FROM {table}";
        var highWaterMark = Math.Max(0, (long)maximum.ExecuteScalar()!);
        if (HasTable(snapshot, "sqlite_sequence"))
        {
            maximum.CommandText = "SELECT seq FROM sqlite_sequence WHERE name=@name COLLATE NOCASE";
            maximum.Parameters.AddWithValue("@name", table);
            if (maximum.ExecuteScalar() is long sequence)
            {
                highWaterMark = Math.Max(highWaterMark, sequence);
            }
        }

        var next = checked(highWaterMark + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        PersonalDatabase.Execute(transaction.Connection!, transaction,
            $"ALTER TABLE {table} ALTER COLUMN Id RESTART WITH {next}");
    }
}
