using System.Data;
using System.Data.Common;
using System.Globalization;
using Microsoft.Extensions.Logging;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Data;
using MomentumGroves.Infrastructure.Mapping;
using MomentumGroves.Models;

namespace MomentumGroves.Repositories;

/// <summary>
/// Persists the personal food and recipe library using the configured database provider.
/// </summary>
/// <param name="database">The configured personal database.</param>
/// <param name="logger">The logger for food library storage failures.</param>
public sealed class FoodLibraryRepository(PersonalDatabase database, ILogger logger)
{
    private const string OperationFailure = "Food library operation {Operation} failed";
    private const string QueryParameter = "@query";
    private const string NameParameter = "@name";

    /// <summary>
    /// Opens a connection to the library database.
    /// </summary>
    /// <returns>An open library database connection.</returns>
    private DbConnection Open()
    {
        return database.Open("food_and_recipes.db");
    }

    private string FoodVersionExpression => database.MobileDataApiEnabled ? "md5(to_jsonb(food)::text)" : "NULL";

    /// <summary>
    /// Finds saved foods by name.
    /// </summary>
    /// <param name="query">The name fragment to search for.</param>
    /// <param name="id">The optional exact food identifier.</param>
    /// <param name="gramsOnly">Whether to include only foods measured in grams.</param>
    /// <returns>The matching saved foods in name order.</returns>
    public List<LibraryFood> Foods(string? query = null, long? id = null, bool gramsOnly = false)
    {
        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                $"SELECT Id, Name, Unit, Kcal, Protein, Carbs, Fat, Fiber, {FoodVersionExpression} " +
                $"FROM CustomFoods AS food WHERE (@id IS NULL OR Id = @id) AND (@query = '' OR {database.FoodNameMatch}) " +
                "AND (NOT @gramsOnly OR Unit = 'g') ORDER BY Name LIMIT 250";
            command.AddParameter("@id", id, DbType.Int64);
            command.AddParameter("@gramsOnly", gramsOnly);
            command.AddParameter(QueryParameter, query?.Trim() ?? "");
            using var reader = command.ExecuteReader();
            var result = new List<LibraryFood>();
            while (reader.Read())
            {
                result.Add(LibraryFoodMapping.Read(reader));
            }

            return result;
        }
        catch (Exception exception) when (exception is not (ArgumentException or KeyNotFoundException))
        {
            logger.LogError(exception, OperationFailure, nameof(Foods));
            throw;
        }
    }

    /// <summary>
    /// Returns a page of saved foods, newest first, matching the entire library.
    /// </summary>
    /// <param name="query">The name fragment to search for.</param>
    /// <param name="page">The requested one-based page number.</param>
    /// <param name="pageSize">The requested number of items per page.</param>
    /// <returns>The matching foods and the total number of matches.</returns>
    public (List<LibraryFood> Items, int Total) PagedFoods(string? query, int page, int pageSize)
    {
        try
        {
            var search = FoodLibraryRules.NormalizeQuery(query);
            using var connection = Open();
            using var count = connection.CreateCommand();
            count.CommandText =
                $"SELECT COUNT(*) FROM CustomFoods WHERE @query = '' OR {database.FoodNameMatch}";
            count.AddParameter(QueryParameter, search);
            var total = Convert.ToInt32(count.ExecuteScalar());
            using var command = connection.CreateCommand();
            command.CommandText =
                $"SELECT Id, Name, Unit, Kcal, Protein, Carbs, Fat, Fiber, {FoodVersionExpression} " +
                $"FROM CustomFoods AS food WHERE @query = '' OR {database.FoodNameMatch} " +
                "ORDER BY Id DESC LIMIT @limit OFFSET @offset";
            command.AddParameter(QueryParameter, search);
            command.AddParameter("@limit", pageSize);
            command.AddParameter("@offset", (long)(page - 1) * pageSize);
            using var reader = command.ExecuteReader();
            var items = new List<LibraryFood>();
            while (reader.Read())
            {
                items.Add(LibraryFoodMapping.Read(reader));
            }

            return (items, total);
        }
        catch (Exception exception) when (exception is not (ArgumentException or KeyNotFoundException))
        {
            logger.LogError(exception, OperationFailure, nameof(PagedFoods));
            throw;
        }
    }

    /// <summary>
    /// Creates or updates a library food.
    /// </summary>
    /// <param name="id">The identifier of the existing item.</param>
    /// <param name="food">The submitted food and nutrition values.</param>
    /// <param name="version">The revision submitted by the client.</param>
    /// <returns>The ID of the inserted or updated food.</returns>
    /// <exception cref="KeyNotFoundException">The food being updated does not exist.</exception>
    /// <exception cref="ArgumentException">The name is duplicated or a linked serving requires the original unit.</exception>
    /// <exception cref="InvalidOperationException">The submitted revision is stale.</exception>
    public long SaveFood(long? id, SaveLibraryFood food, string? version = null)
    {
        try
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();
            if (database.UsesPostgres)
            {
                database.LockFoodWrites(connection, transaction);
                if (id.HasValue && database.MobileDataApiEnabled)
                {
                    VerifyFoodVersion(connection, transaction, id.Value, version, updating: true);
                }

                using var duplicate = connection.CreateCommand();
                duplicate.Transaction = transaction;
                duplicate.CommandText = """
                                        SELECT 1 FROM CustomFoods
                                        WHERE lower(trim(Name)) = lower(@name) AND Id IS DISTINCT FROM @id
                                            AND (@id IS NULL OR EXISTS (SELECT 1 FROM CustomFoods WHERE Id = @id))
                                            AND NOT EXISTS (SELECT 1 FROM CustomFoods WHERE Id = @id AND lower(trim(Name)) = lower(@name))
                                        LIMIT 1
                                        """;
                duplicate.AddParameter(NameParameter, food.Name.Trim());
                duplicate.AddParameter("@id", id, System.Data.DbType.Int64);
                if (duplicate.ExecuteScalar() is not null)
                {
                    throw new ArgumentException("A food with this name already exists.");
                }
            }

            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = id.HasValue
                ? "UPDATE CustomFoods SET Name=@name, Unit=@unit, Kcal=@kcal, Protein=@protein, Carbs=@carbs, " +
                  "Fat=@fat, Fiber=@fiber WHERE Id=@id AND " +
                  "(Unit=@unit OR NOT EXISTS (SELECT 1 FROM Servings WHERE FoodId=@id))"
                : "INSERT INTO CustomFoods(Name,Unit,Kcal,Protein,Carbs,Fat,Fiber) VALUES(@name,@unit,@kcal,@protein," +
                  "@carbs,@fat,@fiber) RETURNING Id";
            if (id.HasValue)
            {
                command.AddParameter("@id", id.Value);
            }

            command.AddParameter(NameParameter, food.Name.Trim());
            command.AddParameter("@unit", food.Unit);
            command.AddParameter("@kcal", food.Kcal);
            command.AddParameter("@protein", food.Protein);
            command.AddParameter("@carbs", food.Carbs);
            command.AddParameter("@fat", food.Fat);
            command.AddParameter("@fiber", food.Fiber, DbType.Double);
            if (!id.HasValue)
            {
                var createdId = (long)command.ExecuteScalar()!;
                transaction.Commit();
                return createdId;
            }

            if (command.ExecuteNonQuery() != 1)
            {
                using var existing = connection.CreateCommand();
                existing.Transaction = transaction;
                existing.CommandText = "SELECT 1 FROM CustomFoods WHERE Id=@id";
                existing.AddParameter("@id", id.Value);
                if (existing.ExecuteScalar() is null)
                {
                    throw new KeyNotFoundException("The food was not found.");
                }

                throw new ArgumentException("Keep the original unit for foods with existing servings.");
            }

            transaction.Commit();
            return id.Value;
        }
        catch (Exception exception)
            when (exception is not (ArgumentException or KeyNotFoundException or InvalidOperationException))
        {
            logger.LogError(exception, OperationFailure, nameof(SaveFood));
            throw;
        }
    }

    /// <summary>
    /// Deletes a food from the library.
    /// </summary>
    /// <param name="id">The identifier of the existing item.</param>
    /// <param name="version">The revision submitted by the client.</param>
    public void DeleteFood(long id, string? version = null)
    {
        try
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();
            database.LockFoodDeletion(connection, transaction);
            if (database.MobileDataApiEnabled)
            {
                VerifyFoodVersion(connection, transaction, id, version);
            }

            using var command = connection.CreateCommand();
            command.Transaction = transaction;

            command.CommandText = "SELECT 1 FROM RecipeIngredients WHERE FoodId=@id LIMIT 1";
            command.AddParameter("@id", id);
            if (command.ExecuteScalar() != null)
            {
                throw new InvalidOperationException("The food is used in a recipe and cannot be deleted.");
            }

            command.CommandText = "DELETE FROM MobileFoodImports WHERE FoodId=@id";
            if (database.HasMobileImports(connection, transaction))
            {
                command.ExecuteNonQuery();
            }

            command.CommandText = "DELETE FROM CustomFoods WHERE Id=@id";
            command.ExecuteNonQuery();
            transaction.Commit();
        }
        catch (Exception exception) when (exception is not (ArgumentException or KeyNotFoundException
                                              or InvalidOperationException))
        {
            logger.LogError(exception, OperationFailure, nameof(DeleteFood));
            throw;
        }
    }

    /// <summary>
    /// Rejects writes when the supplied revision cannot match the stored food.
    /// </summary>
    /// <param name="connection">The connection used for the database operation.</param>
    /// <param name="transaction">The transaction that contains the database operation.</param>
    /// <param name="id">The identifier of the existing item.</param>
    /// <param name="version">The revision submitted by the client.</param>
    /// <param name="updating">Whether a missing row must produce the update endpoint's not-found response.</param>
    /// <exception cref="KeyNotFoundException">The requested update targets a missing food.</exception>
    /// <exception cref="InvalidOperationException">The revision is stale or a deletion targets a missing food.</exception>
    private static void VerifyFoodVersion(DbConnection connection, DbTransaction transaction, long id,
        string? version, bool updating = false)
    {
        using var current = connection.CreateCommand();
        current.Transaction = transaction;
        current.CommandText = "SELECT md5(to_jsonb(food)::text) FROM CustomFoods AS food WHERE Id=@id";
        current.AddParameter("@id", id);
        var revision = current.ExecuteScalar();
        if (updating && revision is null)
        {
            throw new KeyNotFoundException("The food was not found.");
        }

        if (revision is not string stored || stored != version)
        {
            throw new InvalidOperationException(
                "This food changed or was removed. Refresh the food library and review it.");
        }
    }

    /// <summary>
    /// Loads recipe metadata and ingredient nutrition from storage.
    /// </summary>
    /// <param name="id">The optional exact recipe identifier.</param>
    /// <param name="offset">The number of newest recipes to skip, or null to retain name order.</param>
    /// <param name="limit">The maximum number of recipes to load.</param>
    /// <param name="query">The optional recipe name fragment applied before pagination.</param>
    /// <returns>The stored recipes and their ingredient amounts.</returns>
    public List<StoredRecipe> Recipes(long? id = null, long? offset = null, int limit = int.MaxValue, string? query = null)
    {
        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = $"""
                                  WITH SelectedRecipes AS (
                                      SELECT Id, Name, FinishedWeight, CreatedUtc FROM Recipes
                                      WHERE (@id IS NULL OR Id = @id) AND (@query = '' OR {database.FoodNameMatch})
                                      ORDER BY CASE WHEN @newest THEN CreatedUtc END DESC,
                                               CASE WHEN NOT @newest THEN Name END, Id DESC
                                      LIMIT @limit OFFSET @offset
                                  ), Ingredients AS (
                                      SELECT ingredient.RecipeId, ingredient.FoodId, food.Name, food.Unit,
                                             ingredient.Amount,
                                             food.Kcal, food.Protein, food.Carbs, food.Fat, food.Fiber, 0 AS Position
                                      FROM SelectedRecipes recipe
                                      JOIN RecipeIngredients ingredient ON ingredient.RecipeId = recipe.Id
                                      JOIN CustomFoods food ON food.Id = ingredient.FoodId
                                      UNION ALL
                                      SELECT ingredient.RecipeId, NULL, ingredient.Name, ingredient.Unit,
                                             ingredient.Amount,
                                             ingredient.Kcal, ingredient.Protein, ingredient.Carbs, ingredient.Fat,
                                             ingredient.Fiber, ingredient.Position
                                      FROM SelectedRecipes recipe
                                      JOIN ManualRecipeIngredients ingredient ON ingredient.RecipeId = recipe.Id
                                  )
                                  SELECT recipe.Id, recipe.Name, recipe.FinishedWeight, ingredient.FoodId,
                                         ingredient.Name, ingredient.Unit, ingredient.Amount,
                                         ingredient.Kcal, ingredient.Protein, ingredient.Carbs, ingredient.Fat,
                                         ingredient.Fiber, recipe.CreatedUtc
                                  FROM SelectedRecipes recipe
                                  LEFT JOIN Ingredients ingredient ON ingredient.RecipeId = recipe.Id
                                  ORDER BY CASE WHEN @newest THEN recipe.CreatedUtc END DESC,
                                           CASE WHEN NOT @newest THEN recipe.Name END, recipe.Id DESC,
                                           ingredient.Name, ingredient.Position
                                  """;
            command.AddParameter("@id", id, DbType.Int64);
            command.AddParameter("@newest", offset.HasValue);
            command.AddParameter(QueryParameter, FoodLibraryRules.NormalizeQuery(query));
            command.AddParameter("@offset", offset ?? 0);
            command.AddParameter("@limit", limit);
            using var reader = command.ExecuteReader();
            var recipes = new Dictionary<long, (string Name, double? Weight, DateTimeOffset CreatedUtc,
                List<RecipeIngredientDetail> Items)>();
            while (reader.Read())
            {
                var recipeId = reader.GetInt64(0);
                if (!recipes.ContainsKey(recipeId))
                {
                    var weight = reader.GetNullableDouble(2);
                    var createdUtc = DateTimeOffset.Parse(reader.GetString(12),
                        CultureInfo.InvariantCulture);
                    recipes[recipeId] = (reader.GetString(1), weight, createdUtc, new());
                }

                if (!reader.IsDBNull(4))
                {
                    var fiber = reader.GetNullableDouble(11);
                    recipes[recipeId].Items.Add(new RecipeIngredientDetail(
                        FoodId: reader.IsDBNull(3) ? null : reader.GetInt64(3), Name: reader.GetString(4),
                        Unit: reader.GetString(5), Amount: reader.GetDouble(6),
                        Kcal: reader.GetDouble(7), Protein: reader.GetDouble(8),
                        Carbs: reader.GetDouble(9), Fat: reader.GetDouble(10), Fiber: fiber));
                }
            }

            return recipes.Select(pair => new StoredRecipe(pair.Key, pair.Value.Name, pair.Value.Weight,
                pair.Value.CreatedUtc, pair.Value.Items)).ToList();
        }
        catch (Exception exception) when (exception is not (ArgumentException or KeyNotFoundException))
        {
            logger.LogError(exception, OperationFailure, nameof(Recipes));
            throw;
        }
    }

    /// <summary>
    /// Creates or updates a recipe and its ingredients.
    /// </summary>
    /// <param name="id">The identifier of the existing item.</param>
    /// <param name="recipe">The submitted recipe details and ingredients.</param>
    /// <returns>The ID of the inserted or updated recipe.</returns>
    public long SaveRecipe(long? id, SaveRecipe recipe)
    {
        try
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = id.HasValue
                ? "UPDATE Recipes SET Name=@name, FinishedWeight=@weight WHERE Id=@id"
                : """
                  INSERT INTO Recipes(Name, FinishedWeight, CreatedUtc)
                  VALUES(@name, @weight, @created) RETURNING Id
                  """;
            if (id.HasValue)
            {
                command.AddParameter("@id", id.Value);
            }

            command.AddParameter(NameParameter, recipe.Name.Trim());
            command.AddParameter("@weight", recipe.FinishedWeight, DbType.Double);
            if (!id.HasValue)
            {
                command.AddParameter("@created", PersonalDatabase.UtcNow());
                id = (long)command.ExecuteScalar()!;
            }
            else if (command.ExecuteNonQuery() != 1)
            {
                throw new KeyNotFoundException("The recipe was not found.");
            }

            command.Parameters.Clear();
            command.CommandText = "DELETE FROM RecipeIngredients WHERE RecipeId=@id";
            command.AddParameter("@id", id.Value);
            command.ExecuteNonQuery();
            command.CommandText = "DELETE FROM ManualRecipeIngredients WHERE RecipeId=@id";
            command.ExecuteNonQuery();
            for (var position = 0; position < recipe.Ingredients.Count; position++)
            {
                InsertRecipeIngredient(command, id.Value, recipe.Ingredients[position], position);
            }

            transaction.Commit();
            return id.Value;
        }
        catch (DbException exception) when (PersonalDatabase.IsConstraintViolation(exception))
        {
            throw new ArgumentException("Kontrollér ingredienserne i opskriften.", exception);
        }
        catch (Exception exception) when (exception is not (ArgumentException or KeyNotFoundException))
        {
            logger.LogError(exception, OperationFailure, nameof(SaveRecipe));
            throw;
        }
    }

    /// <summary>
    /// Persists a recipe ingredient using its saved food reference or its manual nutrition values.
    /// </summary>
    /// <param name="command">The command associated with the recipe transaction.</param>
    /// <param name="recipeId">The recipe that owns the ingredient.</param>
    /// <param name="ingredient">The validated ingredient and its amount.</param>
    /// <param name="position">The ingredient's position in the submitted recipe.</param>
    private static void InsertRecipeIngredient(DbCommand command, long recipeId, RecipeIngredientInput ingredient, int position)
    {
        command.Parameters.Clear();
        command.AddParameter("@id", recipeId);
        command.AddParameter("@amount", ingredient.Amount);
        if (ingredient.ManualFood is { } food)
        {
            command.CommandText = """
                                  INSERT INTO ManualRecipeIngredients(RecipeId, Position, Name, Unit, Amount, Kcal, Protein, Carbs, Fat, Fiber)
                                  VALUES(@id, @position, @name, @unit, @amount, @kcal, @protein, @carbs, @fat, @fiber)
                                  """;
            command.AddParameter("@position", position);
            command.AddParameter(NameParameter, food.Name.Trim());
            command.AddParameter("@unit", food.Unit);
            command.AddParameter("@kcal", food.Kcal);
            command.AddParameter("@protein", food.Protein);
            command.AddParameter("@carbs", food.Carbs);
            command.AddParameter("@fat", food.Fat);
            command.AddParameter("@fiber", food.Fiber, DbType.Double);
        }
        else
        {
            command.CommandText = "INSERT INTO RecipeIngredients(RecipeId,FoodId,Amount) VALUES(@id,@food,@amount)";
            command.AddParameter("@food", ingredient.FoodId, DbType.Int64);
        }

        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Deletes a recipe and its ingredients.
    /// </summary>
    /// <param name="id">The identifier of the existing item.</param>
    public void DeleteRecipe(long id)
    {
        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM Recipes WHERE Id=@id";
            command.AddParameter("@id", id);
            command.ExecuteNonQuery();
        }
        catch (Exception exception) when (exception is not (ArgumentException or KeyNotFoundException))
        {
            logger.LogError(exception, OperationFailure, nameof(DeleteRecipe));
            throw;
        }
    }

    /// <summary>
    /// Finds serving definitions and resolves their current source names.
    /// </summary>
    /// <param name="query">The optional name fragment.</param>
    /// <param name="id">The optional exact serving identifier.</param>
    /// <param name="offset">The number of matching definitions to skip.</param>
    /// <param name="limit">The maximum number of definitions to return.</param>
    /// <returns>Matching definitions ordered by name and identifier.</returns>
    public List<LibraryServing> Servings(string? query = null, long? id = null, long offset = 0, int limit = int.MaxValue)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
                              SELECT serving.Id, serving.Name, serving.Weight, serving.FoodId, serving.RecipeId,
                                     COALESCE(food.Name, recipe.Name), COALESCE(food.Unit, 'g')
                              FROM Servings serving
                              LEFT JOIN CustomFoods food ON serving.FoodId = food.Id AND food.Unit IN ('g','ml')
                              LEFT JOIN Recipes recipe ON serving.RecipeId = recipe.Id
                              WHERE (@id IS NULL OR serving.Id = @id) AND strpos(lower(serving.Name), lower(@query)) > 0
                              ORDER BY serving.Name, serving.Id
                              LIMIT @limit OFFSET @offset
                              """;
        if (!database.UsesPostgres)
        {
            command.CommandText = command.CommandText.Replace("strpos(", "instr(");
        }

        command.AddParameter(QueryParameter, FoodLibraryRules.NormalizeQuery(query));
        command.AddParameter("@limit", limit);
        command.AddParameter("@offset", offset);
        command.AddParameter("@id", id, DbType.Int64);
        using var reader = command.ExecuteReader();
        var result = new List<LibraryServing>();
        while (reader.Read())
        {
            result.Add(new LibraryServing(reader.GetInt64(0), reader.GetString(1), reader.GetDouble(2),
                reader.IsDBNull(3) ? null : reader.GetInt64(3), reader.IsDBNull(4) ? null : reader.GetInt64(4),
                reader.IsDBNull(5) ? null : reader.GetString(5), reader.GetString(6)));
        }

        return result;
    }

    /// <summary>
    /// Persists a new or existing serving definition.
    /// </summary>
    /// <param name="id">The existing identifier, or null for a new serving.</param>
    /// <param name="serving">The validated definition to store.</param>
    /// <returns>The saved serving identifier.</returns>
    public long SaveServing(long? id, SaveServing serving)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        using var transaction = connection.BeginTransaction();
        command.Transaction = transaction;
        if (database.UsesPostgres)
        {
            database.LockFoodWrites(connection, transaction);
        }

        const string available = "(@food IS NULL OR EXISTS (SELECT 1 FROM CustomFoods WHERE Id=@food AND Unit=@unit))";
        command.AddParameter("@unit", serving.Unit);
        command.CommandText = id.HasValue
            ? "UPDATE Servings SET Name=@name, Weight=@weight, FoodId=@food, RecipeId=@recipe WHERE Id=@id AND " + available + " RETURNING Id"
            : "INSERT INTO Servings(Name, Weight, FoodId, RecipeId) SELECT @name, @weight, @food, @recipe WHERE " + available + " RETURNING Id";
        if (id.HasValue)
        {
            command.AddParameter("@id", id.Value);
        }

        command.AddParameter(NameParameter, serving.Name.Trim());
        command.AddParameter("@weight", serving.Weight);
        command.AddParameter("@food", serving.FoodId, DbType.Int64);
        command.AddParameter("@recipe", serving.RecipeId, DbType.Int64);
        try
        {
            var result = (long?)command.ExecuteScalar() ?? throw new KeyNotFoundException("Serving or source unavailable.");
            transaction.Commit();
            return result;
        }
        catch (System.Data.Common.DbException exception) when (PersonalDatabase.IsConstraintViolation(exception))
        {
            throw new ArgumentException("The selected source is no longer available.", exception);
        }
    }

    /// <summary>
    /// Removes a serving definition from the library.
    /// </summary>
    /// <param name="id">The serving identifier.</param>
    public void DeleteServing(long id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Servings WHERE Id=@id";
        command.AddParameter("@id", id);
        command.ExecuteNonQuery();
    }
}
