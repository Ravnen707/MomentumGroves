using System.Data;
using System.Data.Common;
using Microsoft.Extensions.Hosting;
using MomentumGroves.Data;
using MomentumGroves.Models;

namespace MomentumGroves.Repositories;

/// <summary>Persists mobile food imports in the existing desktop food database.</summary>
public sealed class MobileFoodSyncRepository
{
    private readonly PersonalDatabase _database;

    /// <summary>
    /// Initializes food import persistence with the supplied storage configuration.
    /// </summary>
    /// <param name="environment">The environment that supplies the application content root.</param>
    public MobileFoodSyncRepository(IHostEnvironment environment)
        : this(PersonalDatabase.Local(environment))
    {
    }

    /// <summary>
    /// Initializes food import persistence with the supplied storage configuration.
    /// </summary>
    /// <param name="database">The configured personal database.</param>
    public MobileFoodSyncRepository(PersonalDatabase database)
    {
        _database = database;
    }

    /// <summary>
    /// Persists the mobile batch and acknowledges previously processed items.
    /// </summary>
    /// <param name="foods">The foods submitted for import.</param>
    /// <returns>The import counts and acknowledged mobile IDs.</returns>
    public MobileFoodImportResult Import(List<FoodSyncDto> foods)
    {
        using var connection = _database.Open("food_and_recipes.db");
        using var transaction = connection.BeginTransaction();
        _database.EnsureMobileImports(connection, transaction);

        var imported = 0;
        var skipped = 0;
        var acknowledgedIds = new List<Guid>();
        foreach (var food in foods)
        {
            using var previous = connection.CreateCommand();
            previous.Transaction = transaction;
            previous.CommandText = "SELECT 1 FROM MobileFoodImports WHERE MobileId = @id LIMIT 1";
            previous.AddParameter("@id", food.Id.ToString("D"));
            if (previous.ExecuteScalar() != null)
            {
                skipped++;
                acknowledgedIds.Add(food.Id);
                continue;
            }

            using var duplicate = connection.CreateCommand();
            duplicate.Transaction = transaction;
            duplicate.CommandText = "SELECT 1 FROM CustomFoods WHERE lower(trim(Name)) = lower(@name) LIMIT 1";
            duplicate.AddParameter("@name", food.Name.Trim());
            if (duplicate.ExecuteScalar() != null)
            {
                skipped++;
                acknowledgedIds.Add(food.Id);
                continue;
            }

            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText =
                "INSERT INTO CustomFoods(Name,Unit,Kcal,Protein,Carbs,Fat,Fiber) VALUES(@name,@unit,@kcal,@protein," +
                    "@carbs,@fat,@fiber) RETURNING Id";
            insert.AddParameter("@name", food.Name.Trim());
            insert.AddParameter("@unit", food.Unit);
            insert.AddParameter("@kcal", food.Kcal);
            insert.AddParameter("@protein", food.Protein);
            insert.AddParameter("@carbs", food.Carbs);
            insert.AddParameter("@fat", food.Fat);
            insert.AddParameter("@fiber", food.Fiber, DbType.Double);
            var foodId = (long)insert.ExecuteScalar()!;

            using var mapping = connection.CreateCommand();
            mapping.Transaction = transaction;
            mapping.CommandText = "INSERT INTO MobileFoodImports(MobileId,FoodId) VALUES(@id,@foodId)";
            mapping.AddParameter("@id", food.Id.ToString("D"));
            mapping.AddParameter("@foodId", foodId);
            mapping.ExecuteNonQuery();
            imported++;
            acknowledgedIds.Add(food.Id);
        }

        var servingIds = ImportServings(connection, transaction, foods);
        transaction.Commit();
        return new MobileFoodImportResult(imported, skipped, foods.Count, acknowledgedIds) { AcknowledgedServingIds = servingIds };
    }

    /// <summary>Imports attached servings within the food transaction using the existing request ledger.</summary>
    /// <param name="connection">The desktop library connection.</param>
    /// <param name="transaction">The serialized food import.</param>
    /// <param name="foods">The validated batch.</param>
    /// <returns>Serving requests confirmed in this transaction.</returns>
    private static List<Guid> ImportServings(DbConnection connection, DbTransaction transaction, List<FoodSyncDto> foods)
    {
        var confirmed = new List<Guid>();
        foreach (var food in foods.Where(item => item.Servings is { Count: > 0 }))
        {
            var source = ResolveSource(connection, transaction, food);
            foreach (var serving in food.Servings!)
            {
                ImportServing(connection, transaction, source, serving);
                confirmed.Add(serving.Id);
            }
        }
        return confirmed;
    }

    /// <summary>Requires the exact mapped food or a unique equivalent desktop duplicate.</summary>
    /// <param name="connection">The desktop library connection.</param>
    /// <param name="transaction">The active batch transaction.</param>
    /// <param name="food">The acknowledged mobile food.</param>
    /// <returns>The verified matching desktop food identifier.</returns>
    /// <exception cref="InvalidDataException">No unique matching source exists.</exception>
    private static long ResolveSource(DbConnection connection, DbTransaction transaction, FoodSyncDto food)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT food.Id FROM CustomFoods food LEFT JOIN MobileFoodImports mobileImport ON mobileImport.MobileId = @mobile
            WHERE (mobileImport.FoodId IS NULL OR mobileImport.FoodId = food.Id) AND lower(trim(food.Name)) = lower(@name)
              AND food.Unit = @unit AND food.Kcal = @kcal AND food.Protein = @protein AND food.Carbs = @carbs
              AND food.Fat = @fat
              AND (food.Fiber = @fiber OR (food.Fiber IS NULL AND @fiber IS NULL)) LIMIT 2
            """;
        command.AddParameter("@mobile", food.Id.ToString("D"));
        command.AddParameter("@unit", food.Unit);
        command.AddParameter("@name", food.Name.Trim());
        command.AddParameter("@kcal", food.Kcal);
        command.AddParameter("@protein", food.Protein);
        command.AddParameter("@carbs", food.Carbs);
        command.AddParameter("@fat", food.Fat);
        command.AddParameter("@fiber", food.Fiber, DbType.Double);
        using var reader = command.ExecuteReader();
        var id = reader.Read() ? reader.GetInt64(0) : (long?)null;
        if (id == null || reader.Read())
        {
            throw new InvalidDataException("A serving needs a unique matching food on the PC.");
        }
        return id.Value;
    }

    /// <summary>Inserts a definition once, reserving a distinct request namespace from food UUIDs.</summary>
    /// <param name="connection">The desktop library connection.</param>
    /// <param name="transaction">The active batch transaction.</param>
    /// <param name="foodId">The verified desktop food.</param>
    /// <param name="serving">The pending serving request.</param>
    /// <exception cref="InvalidDataException">The request belongs to a different source.</exception>
    private static void ImportServing(DbConnection connection, DbTransaction transaction, long foodId, ServingRequest serving)
    {
        using var receipt = connection.CreateCommand();
        receipt.Transaction = transaction;
        receipt.CommandText = "INSERT INTO MobileFoodImports(MobileId,FoodId) VALUES(@key,@food) ON CONFLICT(MobileId) DO NOTHING";
        receipt.AddParameter("@key", $"serving:{serving.Id:D}");
        receipt.AddParameter("@food", foodId);
        if (receipt.ExecuteNonQuery() == 0)
        {
            receipt.CommandText = "SELECT 1 FROM MobileFoodImports WHERE MobileId=@key AND FoodId=@food";
            if (receipt.ExecuteScalar() == null)
            {
                throw new InvalidDataException("Serving request identity conflict.");
            }
            return;
        }
        using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = "INSERT INTO Servings(Name,Weight,FoodId) VALUES(@name,@weight,@food)";
        insert.AddParameter("@name", serving.Name.Trim());
        insert.AddParameter("@weight", serving.Weight);
        insert.AddParameter("@food", foodId);
        insert.ExecuteNonQuery();
    }
}
