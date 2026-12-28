using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MomentumGroves.Batch.Jobs;
using MomentumGroves.Repositories;
using Npgsql;

namespace MomentumGroves.Operations.Tests;

public class SnapshotTests
{
    private DirectoryInfo workspace = null!;
    private string path = "";

    /// <summary>
    /// Reserves a private directory for synthetic SQLite data.
    /// </summary>
    [SetUp]
    public void CreateWorkspace()
    {
        workspace = Directory.CreateTempSubdirectory();
        path = Path.Combine(workspace.FullName, "fixture.sqlite");
    }

    /// <summary>
    /// Deletes only the directory allocated by the fixture.
    /// </summary>
    [TearDown]
    public void RemoveWorkspace()
    {
        workspace.Delete(true);
    }

    /// <summary>
    /// Builds a manifest for a known seven-table fixture using the published schema fingerprint format.
    /// </summary>
    /// <returns>The expected schema and independently known counts.</returns>
    private Manifest CreateSnapshot()
    {
        using var database = Snapshot.Open(path, SqliteOpenMode.ReadWriteCreate);
        using var command = database.CreateCommand();
        command.CommandText = SupabaseBackupRepository.BackupSchema;
        command.ExecuteNonQuery();
        command.CommandText = """
            INSERT INTO appstate VALUES ('diary', '{}', '2026-01-01');
            INSERT INTO customfoods VALUES (1, 'Oats', 'g', 1.234, 2, 3, 4, NULL);
            INSERT INTO recipes VALUES (2, 'Breakfast', NULL, '2026-01-01');
            INSERT INTO recipeingredients VALUES (2, 1, 150);
            INSERT INTO manualrecipeingredients VALUES (2, 0, 'Milk', 'ml', 100, 40, 4, 5, 1, 0);
            INSERT INTO mobilefoodimports VALUES ('phone', 1);
            INSERT INTO servings VALUES (3, 'Bowl', 250, NULL, 2);
            """;
        command.ExecuteNonQuery();
        command.CommandText = "SELECT type, name, sql FROM sqlite_schema ORDER BY type, name";
        using var reader = command.ExecuteReader();
        var definitions = new List<string>();
        while (reader.Read())
        {
            object[] fields = new object[3];
            reader.GetValues(fields);
            definitions.Add(JsonSerializer.Serialize(fields));
        }
        var schema = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(definitions)));
        string[] tables = ["appstate", "customfoods", "recipes", "recipeingredients", "manualrecipeingredients", "mobilefoodimports", "servings"];
        return new Manifest("fixture", "", schema, tables.ToDictionary(table => table, _ => 1L));
    }

    /// <summary>
    /// Verifies a complete restore and cancellation without changing source bytes or creating a destination file.
    /// </summary>
    [Test]
    public void RestoreOnlyUsesPrivateMemory()
    {
        var manifest = CreateSnapshot();
        var original = File.ReadAllBytes(path);
        string result = Restore.Verify(path, manifest, default, _ => { });
        Assert.That(result, Does.Contain("7 tables").And.Contain("7 records"));
        using var cancellation = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => Restore.Verify(path, manifest, cancellation.Token, _ => cancellation.Cancel()));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(original));
        Assert.That(workspace.GetFiles().Select(file => file.Name), Is.EqualTo(new[] { "fixture.sqlite" }));
    }

    /// <summary>
    /// Rejects drift in structure, counts, relationships and numerical representation.
    /// </summary>
    /// <param name="corruption">Controlled change to the temporary database.</param>
    [TestCase("CREATE TABLE unexpected (id INTEGER)")]
    [TestCase("DELETE FROM servings")]
    [TestCase("PRAGMA foreign_keys = OFF; UPDATE servings SET recipeid = 999")]
    [TestCase("UPDATE customfoods SET kcal = 1e999")]
    public void DamagedBackupCannotPassRestore(string corruption)
    {
        var manifest = CreateSnapshot();
        using (var database = Snapshot.Open(path, SqliteOpenMode.ReadWrite))
        {
            using var command = database.CreateCommand();
            command.CommandText = corruption;
            command.ExecuteNonQuery();
        }

        var damaged = File.ReadAllBytes(path);
        Assert.Throws<InvalidDataException>(() => Restore.Verify(path, manifest, default, _ => { }));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(damaged));
    }

    /// <summary>
    /// Cancels both backup entry points before opening a provider or creating a destination.
    /// </summary>
    [Test]
    public void CancellationPrecedesConnectionSetup()
    {
        using var source = new NpgsqlConnection();
        var token = new CancellationToken(true);
        Assert.ThrowsAsync<OperationCanceledException>(() => SupabaseBackupRepository.WriteSnapshotAsync(source, path, token));
        Assert.ThrowsAsync<OperationCanceledException>(() => SupabaseBackupRepository.WriteCountedSnapshotAsync(source, path, token));
        Assert.That(source.State, Is.EqualTo(System.Data.ConnectionState.Closed));
        Assert.That(workspace.GetFileSystemInfos(), Is.Empty);
    }
}
