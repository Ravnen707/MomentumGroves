using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using MomentumGroves.Core.Nutrition;
using Npgsql;

namespace MomentumGroves.Batch.Jobs;

internal sealed class Integrity(NpgsqlTransaction transaction, List<JobCheck> checks, CancellationToken token)
{
    private const int SampleLimit = 20;
    // Keys accepted by MomentumDataService. Diagnostic formatting never grants acceptance.
    private static readonly HashSet<string> StateKeys =
    [
        "sunhed.food.v1", "sunhed.workouts.v1", "sunhed.done.v1", "sunhed.training-programs.v1",
        "sunhed.training-programs.v2", "sunhed.training-programs.v3", "sunhed.training-history.v1",
        "sunhed.profile.v1", "sunhed.goal.v1", "sunhed.cheat-days.v1", "sunhed.sick-days.v1",
        "sunhed.weight-history.v1", "sunhed.weight-goals.v1", "sunhed.fiber-start.v1", "momentum.drinks.recent.v1",
        "sunhed.nutrition-breaks.v1"
    ];

    private static readonly (string Table, string Column, string Parent, string OnDelete)[] References =
    [
        ("recipeingredients", "recipeid", "recipes", "c"),
        ("recipeingredients", "foodid", "customfoods", "r"),
        ("manualrecipeingredients", "recipeid", "recipes", "c"),
        ("mobilefoodimports", "foodid", "customfoods", "a"),
        ("servings", "foodid", "customfoods", "n"),
        ("servings", "recipeid", "recipes", "n")
    ];

    /// <summary>
    /// Inspects one consistent version of the seven personal tables. No initialization or repair runs.
    /// </summary>
    internal static async Task InspectAsync(List<JobCheck> checks, CancellationToken token)
    {
        await using var source = Snapshot.Source();
        await using var transaction = await LiveData.BeginAsync(source, token);
        var audit = new Integrity(transaction, checks, token);
        foreach (var entity in LiveData.All)
        {
            await audit.TableAsync(entity);
        }
        foreach (var reference in References)
        {
            await audit.RelationshipAsync(reference.Table, reference.Column, reference.Parent, reference.OnDelete);
        }
        await audit.RulesAsync();
        await transaction.RollbackAsync(token);
    }

    /// <summary>
    /// Checks the PostgreSQL contract from PersonalDatabase, including mandatory columns,
    /// primary keys, nullability and validated check constraints. Identifiers come from fixed metadata.
    /// </summary>
    private async Task TableAsync(Entity entity)
    {
        string table = entity.Table;
        string[] columns = entity.Columns.Split(',');
        var required = new List<string>();
        var expected = new List<string>();
        foreach (string column in columns)
        {
            string type = Entity.ColumnType(column);
            bool nullable = column is "fiber" or "finishedweight" || (table == "servings" && column is ("recipeid" or "foodid"));
            if (!nullable)
            {
                required.Add(column + " IS NULL");
            }
            expected.Add($"('{column}','{type}',{(nullable ? "false" : "true")})");
        }
        string relation = $"to_regclass('momentum_groves.{table}')";
        await CheckAsync(table + " schema", "Missing or incompatible columns. Review the PostgreSQL schema.",
            $"""
            SELECT e.col FROM (VALUES {string.Join(",", expected)}) e(col,typ,required)
            WHERE NOT EXISTS (
                SELECT 1 FROM pg_catalog.pg_attribute a JOIN pg_catalog.pg_class t ON t.oid=a.attrelid
                WHERE t.oid={relation} AND t.relkind IN ('r','p') AND NOT a.attisdropped
                  AND a.attname::text=e.col AND format_type(a.atttypid,a.atttypmod)=e.typ AND a.attnotnull=e.required)
            """);
        await CheckAsync(table + " primary key", "Expected primary key is missing or different.",
            $"""
            SELECT '{entity.Key}' WHERE NOT EXISTS (
                SELECT 1 FROM pg_catalog.pg_constraint c
                WHERE c.conrelid={relation} AND c.contype='p' AND c.convalidated
                  AND (SELECT string_agg(a.attname::text,',' ORDER BY k.ord)
                       FROM unnest(c.conkey) WITH ORDINALITY k(num,ord)
                       JOIN pg_catalog.pg_attribute a ON a.attrelid=c.conrelid AND a.attnum=k.num)='{entity.Key}')
            """);
        string[] constrained = table switch
        {
            "customfoods" => ["unit"],
            "manualrecipeingredients" => ["unit", "amount"],
            "recipeingredients" => ["amount"],
            "servings" => ["weight", "foodid", "recipeid"],
            _ => []
        };
        foreach (string column in constrained)
        {
            await CheckAsync(table + "." + column + " constraint", "Expected validated CHECK constraint missing.",
                $"""
                SELECT '{column}' WHERE NOT EXISTS (
                    SELECT 1 FROM pg_catalog.pg_constraint c JOIN pg_catalog.pg_attribute a
                      ON a.attrelid=c.conrelid AND a.attnum=ANY(c.conkey)
                    WHERE c.conrelid={relation} AND c.contype='c' AND c.convalidated AND a.attname='{column}')
                """);
        }
        await RowsAsync(table, "required values", string.Join(" OR ", required));
        await CheckAsync(table + " duplicate primary key", "Review affected records.",
            $"SELECT location FROM (SELECT ctid::text AS location, count(*) OVER (PARTITION BY {entity.Key}) AS copies " +
            $"FROM momentum_groves.{table}) duplicates WHERE copies > 1");
    }

    /// <summary>
    /// Compares the actual foreign key and delete rule, then checks the corresponding rows independently.
    /// </summary>
    private async Task RelationshipAsync(string table, string column, string parent, string onDelete)
    {
        await CheckAsync(table + "." + column + " foreign key", "Expected validated relationship to " + parent + ".id.",
            $"""
            SELECT '{column}' WHERE NOT EXISTS (
              SELECT 1 FROM pg_catalog.pg_constraint c
              JOIN pg_catalog.pg_attribute a ON a.attrelid=c.conrelid AND c.conkey=ARRAY[a.attnum]
              JOIN pg_catalog.pg_attribute b ON b.attrelid=c.confrelid AND c.confkey=ARRAY[b.attnum]
              WHERE c.contype='f' AND c.convalidated AND c.confdeltype='{onDelete}'
                AND c.conrelid=to_regclass('momentum_groves.{table}') AND a.attname='{column}'
                AND c.confrelid=to_regclass('momentum_groves.{parent}') AND b.attname='id')
            """);
        await RowsAsync(table, "orphan " + column,
            $"r.{column} IS NOT NULL AND NOT EXISTS (SELECT 1 FROM momentum_groves.{parent} p WHERE p.id=r.{column})");
    }

    /// <summary>
    /// Applies FoodLibraryService, mobile import and MomentumDataService validation rules.
    /// SET NULL can leave a source-less serving after deletion, so report it as advisory.
    /// </summary>
    private async Task RulesAsync()
    {
        foreach (string table in new[] { "customfoods", "manualrecipeingredients", "recipes", "servings" })
        {
            await CheckAsync(table + " name", "Blank name or more than 200 characters.",
                $"SELECT {Identifier(table)},name FROM momentum_groves.{table} r",
                row => !row.IsDBNull(1) && (string.IsNullOrWhiteSpace(row.GetString(1)) || row.GetString(1).Length > 200));
        }
        foreach (string table in new[] { "customfoods", "manualrecipeingredients" })
        {
            await RowsAsync(table, "invalid unit", table == "customfoods" ? "unit NOT IN ('g','ml')" : "unit NOT IN ('g','ml','pc')");
            await CheckAsync(table + " nutrition", "Nutrients must be finite and nonnegative.",
                $"SELECT {Identifier(table)},kcal,protein,carbs,fat,fiber FROM momentum_groves.{table} r",
                row => Enumerable.Range(1, 5).Any(i => !row.IsDBNull(i) && !NutrientValue.IsNonNegative(row.GetDouble(i))));
        }
        foreach (var (table, field) in new[] { ("recipeingredients", "amount"), ("manualrecipeingredients", "amount"),
                     ("servings", "weight"), ("recipes", "finishedweight") })
        {
            await RowsAsync(table, "invalid " + field, $"{field} <= 0 OR {field} >= 'Infinity'::float8");
        }
        await RowsAsync("recipeingredients", "nonpositive food id", "foodid <= 0");
        await RowsAsync("recipes", "no ingredients", """
            NOT EXISTS (SELECT 1 FROM momentum_groves.recipeingredients i WHERE i.recipeid=r.id)
            AND NOT EXISTS (SELECT 1 FROM momentum_groves.manualrecipeingredients m WHERE m.recipeid=r.id)
            """);
        await RowsAsync("servings", "multiple sources", "foodid IS NOT NULL AND recipeid IS NOT NULL");
        await RowsAsync("servings", "source removed", "foodid IS NULL AND recipeid IS NULL", true);
        await RowsAsync("servings", "food cannot be measured in grams",
            "EXISTS (SELECT 1 FROM momentum_groves.customfoods f WHERE f.id=r.foodid AND f.unit <> 'g')");
        await RowsAsync("servings", "recipe lacks a gram weight", """
            EXISTS (SELECT 1 FROM momentum_groves.recipes p WHERE p.id=r.recipeid AND p.finishedweight IS NULL AND
                (EXISTS (SELECT 1 FROM momentum_groves.recipeingredients i JOIN momentum_groves.customfoods f
                         ON f.id=i.foodid WHERE i.recipeid=p.id AND f.unit <> 'g')
                 OR EXISTS (SELECT 1 FROM momentum_groves.manualrecipeingredients m WHERE m.recipeid=p.id AND m.unit <> 'g')))
            """);
        await CheckAsync("mobilefoodimports identifier", "Expected a mobile food GUID.",
            "SELECT ctid::text,mobileid FROM momentum_groves.mobilefoodimports",
            row => !row.IsDBNull(1) && !Guid.TryParseExact(row.GetString(1), "D", out _));
        await CheckAsync("appstate documents", "Invalid JSON or over the application size limit.",
            "SELECT key,jsonvalue,ctid::text FROM momentum_groves.appstate", InvalidDocument);
        await CheckAsync("appstate unknown key", "Compare sampled names with MomentumDataService.AllowedKeys. Redacted names show snapshot locations.",
            "SELECT ctid::text,key FROM momentum_groves.appstate",
            row => !row.IsDBNull(1) && !StateKeys.Contains(row.GetString(1)), warning: true, formatSample: UnknownKeySample);
        await RowsAsync("appstate", "blank key", "key ~ '^[[:space:]]*$'");
        foreach (var (table, field) in new[] { ("appstate", "updatedutc"), ("recipes", "createdutc") })
        {
            await CheckAsync(table + " " + field, "Unreadable application timestamp.",
                $"SELECT {Identifier(table)},{field} FROM momentum_groves.{table} r",
                row => !row.IsDBNull(1) && !DateTimeOffset.TryParse(row.GetString(1), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out _));
        }
    }

    /// <summary>
    /// Shows only short identifier segments and version numbers. Reject the entire name
    /// instead of exposing fragments of assignments, opaque tokens or structured data.
    /// </summary>
    private static string UnknownKeySample(NpgsqlDataReader row)
    {
        string key = row.GetString(1);
        if (key.Length <= 64 && Regex.IsMatch(key, @"\A[A-Za-z]{1,20}(?:[._-][A-Za-z]{1,20})*(?:[._-][vV]?[0-9]{1,4})?\z") &&
            !Regex.IsMatch(key, @"password|passwd|pwd|secret|token|credential|bearer|auth|api[._-]?key|private[._-]?key|connection[._-]?string|cookie|session|^sk[._-]|^gh[pousr]_",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            return key;
        }
        string location = row.IsDBNull(0) ? "" : row.GetString(0);
        return Regex.IsMatch(location, @"\A\([0-9]{1,10},[0-9]{1,5}\)\z") ? "redacted " + location : "redacted";
    }

    /// <summary>
    /// Parses stored documents without logging any payload.
    /// </summary>
    private static bool InvalidDocument(NpgsqlDataReader row)
    {
        if (row.IsDBNull(1))
        {
            return false;
        }
        string json = row.GetString(1);
        if (json.Length > 10_000_000)
        {
            return true;
        }
        try
        {
            using var document = JsonDocument.Parse(json);
            return false;
        }
        catch (JsonException)
        {
            return true;
        }
    }

    /// <summary>
    /// Uses numeric application keys or snapshot-local tuple locations for untrusted text keys.
    /// </summary>
    private static string Identifier(string table)
    {
        string key = LiveData.All.Single(e => e.Table == table).Key;
        if (table == "mobilefoodimports")
        {
            return "CASE WHEN r.mobileid ~ '^[0-9a-fA-F-]{36}$' THEN r.mobileid ELSE r.ctid::text END";
        }
        return table == "appstate" ? "r.ctid::text" : $"concat_ws(',',{key})";
    }

    /// <summary>
    /// Runs a fixed application predicate, never SQL derived from user input or stored values.
    /// </summary>
    private Task RowsAsync(string table, string rule, string predicate, bool warning = false)
    {
        return CheckAsync(table + " " + rule, "Review affected records.",
            $"SELECT {Identifier(table)} FROM momentum_groves.{table} r WHERE {predicate}", warning: warning);
    }

    /// <summary>
    /// Uses a savepoint per check to distinguish query failures from confirmed findings.
    /// Counts all affected rows but bounds identifier samples in the execution journal.
    /// </summary>
    private async Task CheckAsync(string name, string detail, string sql, Func<NpgsqlDataReader, bool>? invalid = null,
        bool warning = false, Func<NpgsqlDataReader, string>? formatSample = null)
    {
        token.ThrowIfCancellationRequested();
        await transaction.SaveAsync("inspection", token);
        try
        {
            long count = 0;
            var ids = new List<string>();
            await using var command = new NpgsqlCommand(sql, transaction.Connection, transaction);
            await using var reader = await command.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token))
            {
                if (invalid != null && !invalid(reader))
                {
                    continue;
                }
                count++;
                if (ids.Count < SampleLimit)
                {
                    if (formatSample != null)
                    {
                        ids.Add(formatSample(reader));
                        continue;
                    }
                    string id = reader.IsDBNull(0) ? "" : reader.GetString(0);
                    if (name == "appstate documents" && !StateKeys.Contains(id))
                    {
                        id = reader.GetString(2);
                    }
                    ids.Add(StateKeys.Contains(id) || Guid.TryParseExact(id, "D", out _) || Regex.IsMatch(id, @"\A[0-9(),-]{1,60}\z") || LiveData.All.Any(e =>
                        e.Key == id || e.Columns.Split(',').Contains(id)) ? id : "unavailable");
                }
            }
            checks.Add(new JobCheck(name, count == 0 ? "Passed" : warning ? "Warning" : "Violation",
                count == 0 ? "Checked." : detail, count) { Identifiers = ids.ToArray() });
        }
        catch (PostgresException error) when (!token.IsCancellationRequested &&
            error.SqlState is "40001" or "40P01" or "57P03")
        {
            checks.Add(new JobCheck(name, "Incomplete", "Transient database conflict. Retry the assessment."));
            throw;
        }
        catch (Exception error) when (!token.IsCancellationRequested && error is NpgsqlException or InvalidCastException)
        {
            if (transaction.Connection == null)
            {
                throw;
            }
            await transaction.RollbackAsync("inspection", token);
            checks.Add(new JobCheck(name, "Incomplete", "Check table definitions, read permissions and database availability."));
        }
        await transaction.ReleaseAsync("inspection", token);
    }
}
