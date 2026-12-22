using System.Data;
using MomentumGroves.Repositories;
using Npgsql;

namespace MomentumGroves.Batch.Jobs;

internal sealed record JobCheck(string Name, string State, string Detail, long Count = 0)
{
    public string[] Identifiers { get; init; } = [];
}

internal sealed record Entity(string Table, string Columns, string Key)
{
    /// <summary>
    /// Maps the fixed PersonalDatabase columns to PostgreSQL types for schema and export validation.
    /// </summary>
    internal static string ColumnType(string column)
    {
        return column switch
        {
            "id" or "recipeid" or "foodid" => "bigint",
            "position" => "integer",
            "key" or "jsonvalue" or "updatedutc" or "createdutc" or "name" or "unit" or "mobileid" => "text",
            _ => "double precision"
        };
    }

    /// <summary>
    /// Refuses schema drift before serializing values into a portable file.
    /// </summary>
    internal void CheckProjection(NpgsqlDataReader reader)
    {
        string[] columns = Columns.Split(',');
        if (reader.FieldCount != columns.Length)
        {
            throw new InvalidDataException();
        }
        for (int i = 0; i < columns.Length; i++)
        {
            Type expected = ColumnType(columns[i]) switch
            {
                "text" => typeof(string),
                "integer" => typeof(int),
                "bigint" => typeof(long),
                _ => typeof(double)
            };
            if (reader.GetName(i) != columns[i] || reader.GetFieldType(i) != expected)
            {
                throw new InvalidDataException();
            }
        }
    }
}

internal static class LiveData
{
    // Deliberately fixed projections. Schema additions never enter CSV automatically.
    internal static readonly Entity[] Portable =
    [
        new("customfoods", "id,name,unit,kcal,protein,carbs,fat,fiber", "id"),
        new("recipes", "id,name,finishedweight,createdutc", "id"),
        new("recipeingredients", "recipeid,foodid,amount", "recipeid,foodid"),
        new("manualrecipeingredients", "recipeid,position,name,unit,amount,kcal,protein,carbs,fat,fiber", "recipeid,position"),
        new("mobilefoodimports", "mobileid,foodid", "mobileid"),
        new("servings", "id,name,weight,foodid,recipeid", "id")
    ];

    internal static readonly Entity[] All = [new("appstate", "key,jsonvalue,updatedutc", "key"), .. Portable];

    /// <summary>
    /// Matches the backup repository's consistent read and fails if row security filters the result.
    /// No application initialization or schema migration runs on this connection.
    /// </summary>
    internal static async Task<NpgsqlTransaction> BeginAsync(NpgsqlConnection source, CancellationToken token)
    {
        await source.OpenAsync(token);
        var transaction = await source.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        await using var settings = new NpgsqlCommand(
            "SET TRANSACTION READ ONLY; SET LOCAL row_security = off; SET LOCAL extra_float_digits = 3", source, transaction);
        await settings.ExecuteNonQueryAsync(token);
        return transaction;
    }

    /// <summary>
    /// Tests authentication and optional projection permissions without reading application rows.
    /// Integrity checks must still run when a table or column is missing.
    /// </summary>
    internal static async Task ProbeAsync(bool export, CancellationToken token)
    {
        if (!All.Select(e => e.Table).ToHashSet().SetEquals(SupabaseBackupRepository.Tables))
        {
            throw new InvalidDataException();
        }
        await using var source = Snapshot.Source();
        await using var transaction = await BeginAsync(source, token);
        await using var command = new NpgsqlCommand("SELECT 1", source, transaction);
        await command.ExecuteScalarAsync(token);
        if (export)
        {
            foreach (var entity in Portable)
            {
                command.CommandText = $"SELECT {entity.Columns} FROM momentum_groves.{entity.Table} LIMIT 0";
                await using var reader = await command.ExecuteReaderAsync(token);
                entity.CheckProjection(reader);
            }
        }
        await transaction.RollbackAsync(token);
    }
}
