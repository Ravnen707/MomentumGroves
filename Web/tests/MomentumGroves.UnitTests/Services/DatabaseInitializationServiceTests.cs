using Microsoft.Data.Sqlite;
using MomentumGroves.Data;
using MomentumGroves.Models;
using MomentumGroves.Service;

namespace MomentumGroves.Tests.Services;

[TestFixture]
public class DatabaseInitializationServiceTests : DatabaseServiceTests
{
    /// <summary>
    /// Verifies that setup creates both local databases and preserves existing state when repeated.
    /// </summary>
    [Test]
    public void InitializeLocalDatabases_CreatesMissingFilesAndPreservesStateOnRetry()
    {
        using var database = new PersonalDatabase(DataPath(""));
        var service = new DatabaseInitializationService(database);

        Assert.That(service.GetStatus(), Is.EqualTo(new DatabaseInitializationStatus(true, true, true)));

        service.InitializeLocalDatabases();
        Sql("momentum.db", "CREATE TABLE SetupProbe (Id INTEGER PRIMARY KEY); INSERT INTO SetupProbe VALUES (1);");
        CreateFrida();
        service.InitializeLocalDatabases();

        Assert.That(service.GetStatus(), Is.EqualTo(new DatabaseInitializationStatus(false, false, false)));
        var duplicate = Assert.Throws<SqliteException>(() => Sql("momentum.db", "INSERT INTO SetupProbe VALUES (1);"));
        Assert.That(duplicate!.SqliteExtendedErrorCode, Is.EqualTo(1555),
            "The original primary key should still exist.");
    }

    /// <summary>
    /// Verifies that cloud configuration reports only the missing FRIDA dataset without creating local files.
    /// </summary>
    [Test]
    public void InitializeLocalDatabases_CloudConfigurationDoesNotCreateLocalFiles()
    {
        using var database = new PersonalDatabase(DataPath(""), "Host=localhost;Database=unused;Username=unused");
        var service = new DatabaseInitializationService(database);

        service.InitializeLocalDatabases();

        Assert.That(service.GetStatus(), Is.EqualTo(new DatabaseInitializationStatus(false, false, true)));
        Assert.That(Directory.EnumerateFiles(DataPath("")), Is.Empty);
    }

    /// <summary>
    /// Verifies that status identifies which of the two local databases is missing.
    /// </summary>
    /// <param name="missing">The file removed from the test workspace after setup.</param>
    /// <param name="momentumMissing">Whether the state database should be reported missing.</param>
    /// <param name="foodsMissing">Whether the food database should be reported missing.</param>
    [TestCase("momentum.db", true, false)]
    [TestCase("food_and_recipes.db", false, true)]
    public void GetStatus_OneLocalFileIsMissing_IdentifiesThatFile(string missing, bool momentumMissing,
        bool foodsMissing)
    {
        foreach (var file in new[] { "momentum.db", "food_and_recipes.db" })
        {
            if (file != missing)
            {
                File.WriteAllBytes(DataPath(file), []);
            }
        }

        using var database = new PersonalDatabase(DataPath(""));
        var service = new DatabaseInitializationService(database);

        Assert.That(service.GetStatus(),
            Is.EqualTo(new DatabaseInitializationStatus(momentumMissing, foodsMissing, true)));
    }
}